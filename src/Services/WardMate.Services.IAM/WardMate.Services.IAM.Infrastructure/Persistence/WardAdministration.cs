using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WardMate.Services.IAM.Application.Accounts;
using WardMate.Services.IAM.Application.Common;
using WardMate.Services.IAM.Application.Rbac;
using WardMate.Services.IAM.Domain;
using WardMate.Services.IAM.Domain.Entities;

namespace WardMate.Services.IAM.Infrastructure.Persistence;

/// <summary>WARD-LIFECYCLE-01: đổi tên và ngừng hoạt động phường theo 2 bước. Mã phường không đổi, dòng phường không xóa.</summary>
public sealed class WardAdministration(IamDbContext db, IRbacStore rbac, IWardApplicationCounter applications, TimeProvider clock) : IWardAdministration
{
    private const int MaxNameLength = 255;
    private static WardDto Dto(Ward w) => new(w.Id, w.Code, w.Name, w.Status, w.StatusChangedAtUtc);

    // Dùng chung khóa RBAC với gán phường/tạo tài khoản, nên không thể gán cán bộ xen giữa lúc đếm và lúc đổi trạng thái.
    private Task<Result<T>> Change<T>(Guid actorId, Guid wardId, Func<Ward, Task<Result<T>>> action, CancellationToken ct) => rbac.Exclusive(async () =>
    {
        if (!await rbac.IsAdministrator(actorId, ct)) return Result<T>.Failure(RbacErrors.Forbidden);
        var ward = await db.Wards.SingleOrDefaultAsync(w => w.Id == wardId, ct);
        return ward is null ? Result<T>.Failure(WardErrors.NotFound) : await action(ward);
    }, ct);

    private void SetStatus(Guid actorId, Ward ward, string status, string action)
    {
        var previous = ward.Status;
        ward.Status = status;
        ward.StatusChangedAtUtc = clock.GetUtcNow().UtcDateTime;
        rbac.Audit(actorId, action, null, null, null, JsonSerializer.Serialize(new { ward.Id, ward.Code, previousStatus = previous, status }));
    }

    public Task<Result<WardDto>> Rename(Guid actorId, Guid wardId, string? name, CancellationToken ct)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length is 0 or > MaxNameLength) return Task.FromResult(Result<WardDto>.Failure(WardErrors.InvalidName));
        return Change(actorId, wardId, async ward =>
        {
            // So trong bộ nhớ: lower() của PostgreSQL phụ thuộc collation, dễ sai với chữ hoa có dấu.
            var others = await db.Wards.Where(w => w.Id != wardId).Select(w => w.Name).ToArrayAsync(ct);
            if (others.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) return Result<WardDto>.Failure(WardErrors.NameTaken);
            if (ward.Name != trimmed)
            {
                var previousName = ward.Name;
                ward.Name = trimmed;
                rbac.Audit(actorId, "WARD_UPDATED", null, null, null, JsonSerializer.Serialize(new { ward.Id, ward.Code, previousName, name = trimmed }));
            }
            return Result<WardDto>.Success(Dto(ward));
        }, ct);
    }

    public Task<Result<WardDto>> StopAccepting(Guid actorId, Guid wardId, CancellationToken ct) => Change(actorId, wardId, ward =>
    {
        if (ward.Status == WardStatuses.Inactive) return Task.FromResult(Result<WardDto>.Failure(WardErrors.ReactivateFirst));
        if (ward.Status == WardStatuses.Active) SetStatus(actorId, ward, WardStatuses.NotAccepting, "WARD_STOPPED_ACCEPTING");
        return Task.FromResult(Result<WardDto>.Success(Dto(ward)));
    }, ct);

    public Task<Result<WardDto>> Reactivate(Guid actorId, Guid wardId, CancellationToken ct) => Change(actorId, wardId, ward =>
    {
        if (ward.Status != WardStatuses.Active) SetStatus(actorId, ward, WardStatuses.Active, "WARD_REACTIVATED");
        return Task.FromResult(Result<WardDto>.Success(Dto(ward)));
    }, ct);

    public async Task<Result<WardDeactivationCheckDto>> DeactivationCheck(Guid actorId, Guid wardId, CancellationToken ct)
    {
        if (!await rbac.IsAdministrator(actorId, ct)) return Result<WardDeactivationCheckDto>.Failure(RbacErrors.Forbidden);
        var ward = await db.Wards.AsNoTracking().SingleOrDefaultAsync(w => w.Id == wardId, ct);
        if (ward is null) return Result<WardDeactivationCheckDto>.Failure(WardErrors.NotFound);
        if (await Count(ward.Code, ct) is not { } counts) return Result<WardDeactivationCheckDto>.Failure(WardErrors.WorkflowUnavailable);
        var staff = await ActiveStaff(wardId, ct);
        return Result<WardDeactivationCheckDto>.Success(new(ward.Status, staff, counts.OpenApplicationCount, counts.DocumentsReadyCount,
            ward.Status == WardStatuses.NotAccepting && staff == 0 && counts.OpenApplicationCount == 0));
    }

    public async Task<Result<WardDeactivatedDto>> Deactivate(Guid actorId, Guid wardId, CancellationToken ct)
    {
        if (!await rbac.IsAdministrator(actorId, ct)) return Result<WardDeactivatedDto>.Failure(RbacErrors.Forbidden);
        var current = await db.Wards.AsNoTracking().SingleOrDefaultAsync(w => w.Id == wardId, ct);
        if (current is null) return Result<WardDeactivatedDto>.Failure(WardErrors.NotFound);
        if (current.Status == WardStatuses.Active) return Result<WardDeactivatedDto>.Failure(WardErrors.StopAcceptingFirst);
        // Gọi Workflow trước khi giữ khóa. Phường NOT_ACCEPTING không nhận hồ sơ mới nên số hồ sơ dở dang chỉ giảm.
        if (await Count(current.Code, ct) is not { } counts) return Result<WardDeactivatedDto>.Failure(WardErrors.WorkflowUnavailable);
        return await Change(actorId, wardId, async ward =>
        {
            if (ward.Status == WardStatuses.Active) return Result<WardDeactivatedDto>.Failure(WardErrors.StopAcceptingFirst);
            if (ward.Status == WardStatuses.NotAccepting)
            {
                var staff = await ActiveStaff(wardId, ct);
                if (staff > 0 || counts.OpenApplicationCount > 0)
                    return Result<WardDeactivatedDto>.Failure(WardErrors.NotEmpty(staff, counts.OpenApplicationCount, counts.DocumentsReadyCount));
                SetStatus(actorId, ward, WardStatuses.Inactive, "WARD_DEACTIVATED");
            }
            return Result<WardDeactivatedDto>.Success(new(ward.Id, ward.Code, ward.Name, ward.Status, ward.StatusChangedAtUtc, counts.DocumentsReadyCount));
        }, ct);
    }

    private Task<int> ActiveStaff(Guid wardId, CancellationToken ct) => db.Users.AsNoTracking()
        .CountAsync(u => u.WardId == wardId && u.IsActive && u.UserRoles.Any(r => r.Role.RoleName != RoleNames.RegisteredCitizen), ct);

    private async Task<WardApplicationCounts?> Count(string wardCode, CancellationToken ct)
    {
        try { return await applications.Count(wardCode, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is OperationCanceledException && !ct.IsCancellationRequested) { return null; }
    }
}
