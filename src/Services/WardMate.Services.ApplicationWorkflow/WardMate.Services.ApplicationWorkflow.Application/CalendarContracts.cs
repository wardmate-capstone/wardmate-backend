using WardMate.Services.ApplicationWorkflow.Domain;
namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed record CalendarActor(Guid Id, string? WardCode, bool CanReadWard, bool CanManageWard, bool CanManageNational, string? FullName = null, bool CanReadPublicNational = false);
public sealed record ClosureInput(DateOnly Date, string Reason);
public sealed record ClosureCancelInput(string Reason);
public sealed record ClosureDto(Guid Id, string? WardCode, DateOnly Date, DateTime EffectiveFromUtc, string Reason,
    Guid CreatedBy, DateTime CreatedAtUtc, bool Cancelled, Guid? CancelledBy, DateTime? CancelledAtUtc, string? CancellationReason,
    string? WardName = null, string? CreatedByName = null, string? CancelledByName = null)
{
    public static ClosureDto From(CalendarClosure x) => new(x.Id,x.WardCode,x.ClosureDate,x.EffectiveFromUtc,x.Reason,
        x.CreatedBy,x.CreatedAtUtc,x.CancelledAtUtc != null,x.CancelledBy,x.CancelledAtUtc,x.CancellationReason,
        x.WardName,x.CreatedByName,x.CancelledByName);
}
public sealed record ClosureChange(ClosureDto Closure, int RescheduledApplications, int CancelledShifts = 0, int RestoredShifts = 0);
public sealed record YearlyClosureView(
    int Year,
    string? WardCode,
    int TotalActive,
    int NationalCount,
    int WardCount,
    ClosureDto[] Items);
public sealed record NationalYearPreviewItem(
    DateOnly Date,
    string Reason,
    bool IsSubstitute,
    bool AlreadyExists,
    bool IsPast,
    string? ExistingReason);
public sealed record NationalYearPreview(
    int Year,
    int NewCount,
    int ExistingCount,
    int PastCount,
    NationalYearPreviewItem[] Items);
public sealed record NationalYearSyncInput(
    int Year,
    bool UseVietnamPreset = true,
    bool IncludeSubstituteDays = true,
    bool NationalDayAdjacentBefore = false,
    ClosureInput[]? Overrides = null);
public sealed record NationalYearSyncResult(
    int Year,
    int AddedCount,
    int SkippedExistingCount,
    int SkippedPastCount,
    int RescheduledApplications,
    ClosureDto[] AddedClosures,
    int CancelledShifts = 0);
public sealed record TodayHolidayNotice(
    DateOnly Date,
    bool IsHoliday,
    bool NotificationQueued,
    string? Message,
    ClosureDto[] Closures);
public interface ICalendarClosureService
{
    Task<WorkflowResult<ClosureDto[]>> List(CalendarActor actor, DateOnly from, DateOnly to, CancellationToken ct);
    Task<WorkflowResult<YearlyClosureView>> ListByYear(CalendarActor actor, int year, string? wardCode, bool includeCancelled, CancellationToken ct);
    Task<WorkflowResult<TodayHolidayNotice>> GetToday(CalendarActor actor, bool notifyInApp, CancellationToken ct);
    Task<WorkflowResult<NationalYearPreview>> PreviewNationalYear(CalendarActor actor, int year, bool includeSubstituteDays, bool nationalDayAdjacentBefore, CancellationToken ct);
    Task<WorkflowResult<NationalYearSyncResult>> SyncNationalYear(CalendarActor actor, NationalYearSyncInput input, CancellationToken ct);
    Task<WorkflowResult<ClosureChange>> Create(CalendarActor actor, ClosureInput input, bool national, CancellationToken ct);
    Task<WorkflowResult<ClosureChange>> Cancel(CalendarActor actor, Guid id, ClosureCancelInput input, CancellationToken ct);
}
