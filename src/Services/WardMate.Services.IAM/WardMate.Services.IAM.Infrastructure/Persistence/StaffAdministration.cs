using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WardMate.Services.IAM.Application.Accounts;
using WardMate.Services.IAM.Application.Common;
using WardMate.Services.IAM.Application.DTOs;
using WardMate.Services.IAM.Application.Interfaces;
using WardMate.Services.IAM.Application.Rbac;
using WardMate.Services.IAM.Domain;
using WardMate.Services.IAM.Domain.Entities;

namespace WardMate.Services.IAM.Infrastructure.Persistence;

public sealed class StaffAdministration(IamDbContext db, ManagementScope scope, IRbacStore rbac,
    IPasswordHasher passwords, TimeProvider clock) : IStaffAdministration
{
    public async Task<Result<ManagedUserPage>> ListUsers(Guid actorId, int page, int pageSize, CancellationToken ct)
    {
        if (!await scope.CanManage(actorId, ct)) return Result<ManagedUserPage>.Failure(RbacErrors.Forbidden);
        var query = scope.VisibleUsers(actorId).AsNoTracking();
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new ManagedUserDto(x.Id, x.Username, x.Email, x.IsActive, x.WardId,
                x.Ward == null ? null : x.Ward.Name,
                x.Profile == null ? null : new UserProfileDto(x.Profile.FullName, x.Profile.IdentityNumber,
                    x.Profile.PhoneNumber, x.Profile.DateOfBirth, x.Profile.Gender,
                    x.Profile.PermanentAddress, x.Profile.TemporaryAddress),
                x.UserRoles.OrderBy(r => r.Role.RoleName).Select(r => new ManagedRoleDto(r.RoleId, r.Role.RoleName)).ToArray())).ToArrayAsync(ct);
        return Result<ManagedUserPage>.Success(new(items, page, pageSize, total));
    }

    public async Task<Result<WardDto[]>> ListWards(Guid actorId, string[]? statuses, CancellationToken ct)
    {
        if (!await scope.CanManage(actorId, ct)) return Result<WardDto[]>.Failure(RbacErrors.Forbidden);
        var admin = await rbac.IsAdministrator(actorId, ct);
        var query = db.Wards.AsNoTracking().Where(w => admin || db.Users.Any(u => u.Id == actorId && u.WardId == w.Id));
        return Result<WardDto[]>.Success(await query.Where(w => statuses == null || statuses.Contains(w.Status)).OrderBy(w => w.Code)
            .Select(w => new WardDto(w.Id, w.Code, w.Name, w.Status, w.StatusChangedAtUtc)).ToArrayAsync(ct));
    }

    public Task<Result<WardDto>> CreateWard(Guid actorId, string code, string name, CancellationToken ct) => rbac.Exclusive(async () =>
    {
        if (!await rbac.IsAdministrator(actorId, ct)) return Result<WardDto>.Failure(RbacErrors.Forbidden);
        var normalized = code.Trim().ToUpperInvariant();
        if (await db.Wards.AnyAsync(w => w.Code == normalized, ct))
            return Result<WardDto>.Failure(new("iam.ward_exists", "Mã phường đã tồn tại.", ErrorKind.Conflict));
        var ward = new Ward { Code = normalized, Name = name.Trim() };
        db.Wards.Add(ward);
        rbac.Audit(actorId, "ward.created", null, null, null, JsonSerializer.Serialize(new { ward.Id, ward.Code }));
        return Result<WardDto>.Success(new(ward.Id, ward.Code, ward.Name, ward.Status, ward.StatusChangedAtUtc));
    }, ct);

    public Task<Result<bool>> AssignWard(Guid actorId, Guid userId, Guid? wardId, CancellationToken ct) => rbac.Exclusive(async () =>
    {
        if (!await rbac.IsAdministrator(actorId, ct)) return Result<bool>.Failure(RbacErrors.Forbidden);
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user is null) return Result<bool>.Failure(RbacErrors.UserNotFound);
        if (wardId.HasValue && !await db.Wards.AnyAsync(w => w.Id == wardId, ct))
            return Result<bool>.Failure(new("iam.ward_not_found", "Không tìm thấy phường.", ErrorKind.NotFound));
        if (wardId.HasValue && await db.Wards.AnyAsync(w => w.Id == wardId && w.Status == WardStatuses.Inactive, ct))
            return Result<bool>.Failure(WardErrors.Inactive);
        var previousWardId = user.WardId;
        user.WardId = wardId;
        user.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.RefreshTokens.Where(t => t.UserId == userId && !t.IsRevoked)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsRevoked, true), ct);
        rbac.Audit(actorId, "account.ward_changed", userId, null, null, JsonSerializer.Serialize(new { previousWardId, wardId }));
        return Result<bool>.Success(true);
    }, ct);

    public Task<Result<ManagedUserDto>> CreateManager(Guid actorId, CreateManagerInput input, CancellationToken ct) =>
        CreateAdministratorStaff(actorId, input.Username, input.Email, input.Password, input.FullName, input.WardId,
            RoleNames.Manager, "account.manager_created", ct);

    public Task<Result<ManagedUserDto>> CreateProcedureManager(Guid actorId, CreateProcedureManagerInput input, CancellationToken ct) =>
        CreateAdministratorStaff(actorId, input.Username, input.Email, input.Password, input.FullName, input.WardId,
            RoleNames.ProcedureManager, "account.procedure_manager_created", ct);

    private async Task<Result<ManagedUserDto>> CreateAdministratorStaff(Guid actorId, string rawUsername, string rawEmail,
        string password, string fullName, Guid? wardId, string roleName, string action, CancellationToken ct)
    {
        var result = await rbac.Exclusive(async () =>
        {
            // Recheck authorization under the same lock as role/account mutations.
            if (!await rbac.IsAdministrator(actorId, ct) || !await rbac.HasPermission(actorId, "iam.accounts.manage", ct))
                return Result<ManagedUserDto>.Failure(RbacErrors.Forbidden);
            if (roleName == RoleNames.Manager && wardId is null)
                return Result<ManagedUserDto>.Failure(new("iam.ward_required", "Cần chọn phường công tác cho lãnh đạo.", ErrorKind.BadRequest));
            var ward = wardId.HasValue ? await db.Wards.AsNoTracking().SingleOrDefaultAsync(w => w.Id == wardId, ct) : null;
            if (wardId.HasValue && ward is null)
                return Result<ManagedUserDto>.Failure(new("iam.ward_not_found", "Không tìm thấy phường công tác hợp lệ.", ErrorKind.NotFound));
            if (ward?.Status == WardStatuses.Inactive) return Result<ManagedUserDto>.Failure(WardErrors.Inactive);
            var username = rawUsername.Trim().ToLowerInvariant();
            var email = rawEmail.Trim().ToLowerInvariant();
            if (await db.Users.AnyAsync(u => u.Username == username || u.Email == email, ct))
                return Result<ManagedUserDto>.Failure(AuthErrors.DuplicateAccount);
            var role = await db.Roles.SingleOrDefaultAsync(r => r.RoleName == roleName, ct);
            if (role is null) return Result<ManagedUserDto>.Failure(RbacErrors.RoleNotFound);
            var now = clock.GetUtcNow().UtcDateTime;
            var user = new User { Username = username, Email = email, PasswordHash = passwords.Hash(password),
                WardId = wardId, CreatedAt = now, UpdatedAt = now };
            user.Profile = new UserProfile { UserId = user.Id, FullName = fullName.Trim(), UpdatedAt = now };
            user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
            db.Users.Add(user);
            rbac.Audit(actorId, action, user.Id, role.Id, null, JsonSerializer.Serialize(new { wardId }));
            return Result<ManagedUserDto>.Success(new(user.Id, user.Username, user.Email, user.IsActive, wardId, ward?.Name,
                UserProfileDto.From(user.Profile), [new(role.Id, roleName)]));
        }, ct);
        // Registration does not share the RBAC advisory lock. Unique indexes remain the race guard.
        return result.Error == RbacErrors.Duplicate ? Result<ManagedUserDto>.Failure(AuthErrors.DuplicateAccount) : result;
    }

    public Task<Result<ManagedUserDto>> CreateFrontDesk(Guid actorId, CreateFrontDeskInput input, CancellationToken ct) => rbac.Exclusive(async () =>
    {
        if (!await scope.CanManage(actorId, ct)) return Result<ManagedUserDto>.Failure(RbacErrors.Forbidden);
        var admin = await rbac.IsAdministrator(actorId, ct);
        var actorWardId = await db.Users.Where(u => u.Id == actorId).Select(u => u.WardId).SingleAsync(ct);
        if (!admin && input.WardId.HasValue && input.WardId != actorWardId)
            return Result<ManagedUserDto>.Failure(RbacErrors.Forbidden);
        var wardId = admin ? input.WardId : actorWardId;
        var ward = await db.Wards.AsNoTracking().SingleOrDefaultAsync(w => w.Id == wardId, ct);
        if (ward is null) return Result<ManagedUserDto>.Failure(new("iam.ward_not_found", "Cần chọn phường công tác hợp lệ.", ErrorKind.NotFound));
        if (ward.Status == WardStatuses.Inactive) return Result<ManagedUserDto>.Failure(WardErrors.Inactive);
        var username = input.Username.Trim().ToLowerInvariant();
        var email = input.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Username == username || u.Email == email, ct))
            return Result<ManagedUserDto>.Failure(AuthErrors.DuplicateAccount);
        var role = await db.Roles.SingleAsync(r => r.RoleName == RoleNames.FrontDeskOfficer, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var user = new User { Username = username, Email = email, PasswordHash = passwords.Hash(input.Password),
            WardId = ward.Id, CreatedAt = now, UpdatedAt = now };
        user.Profile = new UserProfile { UserId = user.Id, FullName = input.FullName.Trim(), UpdatedAt = now };
        user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
        db.Users.Add(user);
        rbac.Audit(actorId, "account.front_desk_created", user.Id, role.Id, null, JsonSerializer.Serialize(new { wardId = ward.Id }));
        return Result<ManagedUserDto>.Success(new(user.Id, user.Username, user.Email, true, ward.Id, ward.Name,
            UserProfileDto.From(user.Profile), [new(role.Id, RoleNames.FrontDeskOfficer)]));
    }, ct);
}
