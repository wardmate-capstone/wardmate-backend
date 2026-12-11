using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed record GlobalLeaveQuotaInput(int Year, double MaxMonthlyDays, double MaxYearlyDays);
public sealed record WardLeaveQuotaInput(int Year, double MonthlyDays, double YearlyDays);

public sealed record LeaveQuotaPolicyView(
    int Year,
    string? WardCode,
    double MaxMonthlyDays,
    double MaxYearlyDays,
    Guid UpdatedBy,
    string? UpdatedByName,
    DateTime UpdatedAtUtc)
{
    public static LeaveQuotaPolicyView From(LeaveAllowancePolicy p) => new(
        p.Year,
        p.WardCode,
        p.MaxMonthlyDays,
        p.MaxYearlyDays,
        p.UpdatedBy,
        p.UpdatedByName,
        p.UpdatedAtUtc);
}

public sealed record OfficerQuotaBalanceView(
    int Year,
    int Month,
    string WardCode,
    Guid OfficerId,
    string? FullName,
    bool IsQuotaConfigured,
    double? MaxMonthlyDays,
    double? MaxYearlyDays,
    double MonthlyApprovedDays,
    double MonthlyPendingDays,
    double? MonthlyRemainingDays,
    double YearlyApprovedDays,
    double YearlyPendingDays,
    double? YearlyRemainingDays);

public sealed record WardLeaveQuotaOverview(
    int Year,
    int Month,
    string WardCode,
    LeaveQuotaPolicyView? GlobalPolicy,
    LeaveQuotaPolicyView? WardPolicy,
    double? EffectiveMonthlyDays,
    double? EffectiveYearlyDays,
    OfficerQuotaBalanceView[] Officers);

public interface ILeaveQuotaService
{
    Task<WorkflowResult<LeaveQuotaPolicyView?>> GetGlobal(CalendarActor actor, int year, CancellationToken ct);
    Task<WorkflowResult<LeaveQuotaPolicyView>> SetGlobal(CalendarActor actor, GlobalLeaveQuotaInput input, CancellationToken ct);
    Task<WorkflowResult<WardLeaveQuotaOverview>> GetWard(ReviewActor actor, int year, int? month, string token, CancellationToken ct);
    Task<WorkflowResult<LeaveQuotaPolicyView>> SetWard(ReviewActor actor, WardLeaveQuotaInput input, CancellationToken ct);
    Task<WorkflowResult<OfficerQuotaBalanceView>> GetMyQuota(ReviewActor actor, int? year, int? month, CancellationToken ct);
}
