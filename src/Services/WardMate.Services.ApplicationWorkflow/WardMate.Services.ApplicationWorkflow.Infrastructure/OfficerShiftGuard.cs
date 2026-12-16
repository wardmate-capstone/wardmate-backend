using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

/// <summary>WF-CLAIM-SHIFT-01: dùng chung điều kiện ca làm/nghỉ phép với luồng điều phối của Manager.</summary>
public sealed class OfficerShiftGuard(WorkflowDbContext db, TimeProvider clock, IOptions<StaffingOptions> staffingOptions) : IOfficerShiftGuard
{
    public Task<string[]> ClaimBlockers(Guid officerId, string wardCode, CancellationToken ct) =>
        StaffingLocks.Availability(db, officerId, wardCode, clock.GetUtcNow().UtcDateTime, ct, staffingOptions.Value.SkipShiftCheck);
    public async Task<Guid?> AssigneeOnLeave(Guid applicationId, CancellationToken ct)
    {
        var app = await db.Applications.AsNoTracking().Where(x => x.Id == applicationId).Select(x => new { x.AssignedOfficerId, x.WardCode }).SingleOrDefaultAsync(ct);
        if (app?.AssignedOfficerId is not { } officer) return null;
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.Leaves.AnyAsync(x => x.OfficerId == officer && x.WardCode == app.WardCode && x.Status == "APPROVED" && x.StartsAtUtc <= now && x.EndsAtUtc > now, ct)
            ? officer : null;
    }
}
