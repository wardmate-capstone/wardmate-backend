using Microsoft.Extensions.Options;
using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

/// <summary>WF-CLAIM-SHIFT-01: dùng chung điều kiện ca làm/nghỉ phép với luồng điều phối của Manager.</summary>
public sealed class OfficerShiftGuard(WorkflowDbContext db, TimeProvider clock, IOptions<StaffingOptions> staffingOptions) : IOfficerShiftGuard
{
    public Task<string[]> ClaimBlockers(Guid officerId, string wardCode, CancellationToken ct) =>
        StaffingLocks.Availability(db, officerId, wardCode, clock.GetUtcNow().UtcDateTime, ct, staffingOptions.Value.SkipShiftCheck);
}
