using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed record ShiftInput(Guid OfficerId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool AllowClosure = false);
public sealed record LeaveInput(DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Reason);
public sealed record LeaveDecisionInput(int ExpectedVersion, string Decision, string Reason);
public sealed record StaffingReason(string Reason);
public sealed record LeaveDetailView(OfficerLeave Leave, bool HasSubmittedDocx, Guid? SubmittedRevisionId, string? Sha256);
public sealed record LeaveShiftImpact(Guid ShiftId, DateTime ShiftStartsAtUtc, DateTime ShiftEndsAtUtc,
    DateTime OverlapStartsAtUtc, DateTime OverlapEndsAtUtc);
public sealed record WardShiftView(Guid OfficerId, OfficerShift[] Shifts);
public sealed record LeaveSummaryCounts(
    int TotalRequests,
    int ApprovedRequests,
    int PendingRequests,
    int RejectedRequests,
    int CancelledRequests,
    double ApprovedDays,
    double ApprovedHours);
public sealed record OfficerLeaveStatisticsItem(
    Guid OfficerId,
    string? FullName,
    int TotalRequests,
    int ApprovedRequests,
    int PendingRequests,
    int RejectedRequests,
    int CancelledRequests,
    double ApprovedDays,
    double ApprovedHours);
public sealed record MonthlyLeaveStatisticsItem(
    int Month,
    int TotalRequests,
    int ApprovedRequests,
    int PendingRequests,
    int RejectedRequests,
    int CancelledRequests,
    double ApprovedDays,
    double ApprovedHours);
public sealed record LeaveStatisticsView(
    int Year,
    int? Month,
    string WardCode,
    LeaveSummaryCounts Totals,
    OfficerLeaveStatisticsItem[] ByOfficer,
    MonthlyLeaveStatisticsItem[] MonthlyBreakdown);
public interface IStaffingService
{
    Task<WorkflowResult<OfficerShift[]>> Shifts(ReviewActor actor, DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
    Task<WorkflowResult<WardShiftView[]>> WardShifts(ReviewActor actor, int year, int month, CancellationToken ct);
    Task<WorkflowResult<OfficerShift>> CreateShift(ReviewActor actor, ShiftInput input, string token, CancellationToken ct);
    Task<WorkflowResult<OfficerShift>> CancelShift(ReviewActor actor, Guid id, StaffingReason input, CancellationToken ct);
    Task<WorkflowResult<OfficerLeave[]>> Leaves(ReviewActor actor, DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
    Task<WorkflowResult<LeaveStatisticsView>> LeaveStatistics(ReviewActor actor, int year, int? month, Guid? officerId, string token, CancellationToken ct);
    Task<WorkflowResult<LeaveDetailView>> LeaveDetail(ReviewActor actor, Guid id, CancellationToken ct);
    Task<WorkflowResult<LeaveShiftImpact[]>> ShiftImpact(ReviewActor actor, Guid id, CancellationToken ct);
    Task<WorkflowResult<OfficerLeave>> RequestLeave(ReviewActor actor, LeaveInput input, CancellationToken ct);
    Task<WorkflowResult<OfficerLeave>> DecideLeave(ReviewActor actor, Guid id, LeaveDecisionInput input, CancellationToken ct);
    Task<WorkflowResult<DispatchApplication[]>> Impact(ReviewActor actor, Guid id, CancellationToken ct);
    Task<WorkflowResult<OfficerLeaveDecision[]>> LeaveHistory(ReviewActor actor, Guid id, CancellationToken ct);
}
