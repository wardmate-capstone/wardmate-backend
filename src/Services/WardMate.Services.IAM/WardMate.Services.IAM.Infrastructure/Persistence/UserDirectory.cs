using Microsoft.EntityFrameworkCore;
using WardMate.Services.IAM.Application.Accounts;
using WardMate.Services.IAM.Application.Common;
using WardMate.Services.IAM.Application.Rbac;
using WardMate.Services.IAM.Domain;

namespace WardMate.Services.IAM.Infrastructure.Persistence;

public sealed class UserDirectory(IamDbContext db, ManagementScope scope, IRbacStore rbac, ICategoryDirectory categories) : IUserDirectory
{
    public async Task<Result<DirectoryPage>> List(DirectoryQuery r, CancellationToken ct)
    {
        var actor = await Access(r.ActorId, ct);
        if (actor is null || !actor.Permissions.Contains("iam.accounts.read") ||
            (r.Admin ? !actor.Roles.Contains(RoleNames.ItAdmin) : !actor.Roles.Contains(RoleNames.Manager) || actor.WardCode is null))
            return Result<DirectoryPage>.Failure(RbacErrors.Forbidden);
        var q = r.Admin ? db.Users.AsNoTracking() : scope.VisibleUsers(r.ActorId).AsNoTracking()
            .Where(x => x.UserRoles.Any(ur => ur.Role.RoleName == RoleNames.FrontDeskOfficer));
        // Explicit ward filtering never expands the manager's server-side scope.
        var f = r.Filter;
        if (!string.IsNullOrWhiteSpace(f.WardCode)) { var ward = f.WardCode.Trim().ToUpperInvariant(); q = q.Where(x => x.Ward != null && x.Ward.Code == ward); }
        if (f.AssignedCategory is not null) q = q.Where(x => x.AssignedCategories.Contains(f.AssignedCategory.Value));
        if (!string.IsNullOrWhiteSpace(f.Role)) { var role = f.Role.Trim().ToUpperInvariant(); q = q.Where(x => x.UserRoles.Any(ur => ur.Role.RoleName == role)); }
        // "@username" is a common way to type a login name; the leading '@' is not part of any stored username.
        var search = f.Search?.Trim().TrimStart('@').Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(x => EF.Functions.ILike(x.Username, pattern, "\\") || EF.Functions.ILike(x.Email, pattern, "\\") || x.Profile != null &&
                (EF.Functions.ILike(x.Profile.FullName, pattern, "\\") || x.Profile.IdentityNumber != null && EF.Functions.ILike(x.Profile.IdentityNumber, pattern, "\\")));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(x => x.Username).ThenBy(x => x.Id).Skip((f.Page - 1) * f.PageSize).Take(f.PageSize)
            .Select(x => new DirectoryUser(x.Id, x.Username, x.Email, x.Profile == null ? null : x.Profile.FullName,
                x.Profile == null ? null : x.Profile.IdentityNumber, x.IsActive, x.Ward == null ? null : x.Ward.Code,
                x.UserRoles.Select(ur => ur.Role.RoleName).ToArray(), x.AssignedCategories,
                // BE-G: quyền của chính người được liệt kê (không phải của người gọi), bỏ trùng như Access().
                x.UserRoles.SelectMany(ur => ur.Role.RolePermissions).Select(rp => rp.Permission.PermissionCode).Distinct().ToArray()))
            .ToArrayAsync(ct);
        return Result<DirectoryPage>.Success(new(items, f.Page, f.PageSize, total));
    }
    public Task<Result<bool>> Assign(AssignCategoriesCommand r, CancellationToken ct) => rbac.Exclusive(async () =>
    {
        var actor = await Access(r.ActorId, ct);
        if (actor is null || !actor.Permissions.Contains("iam.accounts.manage")) return Result<bool>.Failure(RbacErrors.Forbidden);
        var user = await scope.VisibleUsers(r.ActorId).SingleOrDefaultAsync(x => x.Id == r.UserId &&
            x.UserRoles.Any(ur => ur.Role.RoleName == RoleNames.FrontDeskOfficer), ct);
        if (user is null) return Result<bool>.Failure(RbacErrors.UserNotFound);
        int[] valid;
        try { valid = await categories.ReadIds(ct); }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is OperationCanceledException && !ct.IsCancellationRequested)
        { return Result<bool>.Failure(new("iam.catalog_unavailable", "Chưa xác minh được lĩnh vực từ Catalog. Vui lòng thử lại.", ErrorKind.ServiceUnavailable)); }
        if (r.Categories.Except(valid).Any())
            return Result<bool>.Failure(new("iam.invalid_categories", "Có lĩnh vực không tồn tại. Hãy tải lại danh sách lĩnh vực.", ErrorKind.BadRequest));
        var before = user.AssignedCategories.Order().ToArray();
        var after = r.Categories.Order().ToArray();
        if (before.SequenceEqual(after)) return Result<bool>.Success(true);
        user.AssignedCategories = after; user.UpdatedAt = DateTime.UtcNow;
        rbac.Audit(r.ActorId, "OFFICER_CATEGORIES_ASSIGNED", user.Id, null, null,
            System.Text.Json.JsonSerializer.Serialize(new { before, after }));
        await db.SaveChangesAsync(ct); return Result<bool>.Success(true);
    }, ct);
    public static string DisplayNameOf(string? fullName, string username) =>
        !string.IsNullOrWhiteSpace(fullName) ? fullName.Trim() : username;

    public async Task<AccessContextDto?> Access(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Include(x => x.Profile).Include(x => x.Ward).Include(x => x.UserRoles)
            .ThenInclude(x => x.Role).ThenInclude(x => x.RolePermissions).ThenInclude(x => x.Permission)
            .SingleOrDefaultAsync(x => x.Id == userId && x.IsActive, ct);
        return user is null ? null : new(user.Id, user.Ward?.Code, user.UserRoles.Select(x => x.Role.RoleName).Distinct().ToArray(),
            user.UserRoles.SelectMany(x => x.Role.RolePermissions).Select(x => x.Permission.PermissionCode).Distinct().ToArray(), user.AssignedCategories, DisplayNameOf(user.Profile?.FullName, user.Username));
    }
    public async Task<AssignmentOfficerDto?> AssignmentOfficer(Guid actor, Guid id, CancellationToken ct)
    {
        var access = await Access(actor, ct);
        if (access is null || !access.Roles.Contains(RoleNames.Manager) || !access.Permissions.Contains("workflow.assign.manage") || string.IsNullOrWhiteSpace(access.WardCode)) return null;
        return await db.Users.AsNoTracking().Where(x => x.Id == id && x.IsActive && x.Ward != null && x.Ward.Code == access.WardCode
            && x.UserRoles.Any(r => r.Role.RoleName == RoleNames.FrontDeskOfficer) && !x.UserRoles.Any(r => r.Role.RoleName == RoleNames.Manager))
            .Select(x => new AssignmentOfficerDto(x.Id, x.Profile == null ? null : x.Profile.FullName, x.Ward == null ? null : x.Ward.Code)).SingleOrDefaultAsync(ct);
    }
    public Task<WardDto[]> Wards(bool includeInactive, CancellationToken ct) => db.Wards.AsNoTracking()
        .Where(x => includeInactive || x.Status == WardMate.Services.IAM.Domain.Entities.WardStatuses.Active).OrderBy(x => x.Code)
        .Select(x => new WardDto(x.Id, x.Code, x.Name, x.Status, x.StatusChangedAtUtc)).ToArrayAsync(ct);
}
