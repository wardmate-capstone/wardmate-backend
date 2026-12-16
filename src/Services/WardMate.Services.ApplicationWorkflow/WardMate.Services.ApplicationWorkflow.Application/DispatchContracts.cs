using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed record DispatchAssignmentInput(Guid OfficerId, long ExpectedAssignmentVersion, string Reason);
// DISPATCH-SEARCH-01: tham số tùy chọn; không truyền thì giữ hành vi cũ (cũ nhất trước, không lọc).
public sealed record DispatchListQuery(int Page = 1, int PageSize = 20, string? Search = null, string? Sort = null, string? Status = null);
public sealed record DispatchOfficer(Guid Id, string? FullName, bool IsActive, string? WardCode, string[] Roles, int[] AssignedCategories, string[]? Permissions = null);
public sealed record DispatchOfficerPage(DispatchOfficer[] Items, int Total);
public sealed record DispatchCandidate(Guid OfficerId, string? FullName, bool Eligible, int ActiveApplicationCount, string[] BlockingReasons);
public sealed record DispatchApplication(Guid Id, string? ApplicationCode, Guid ProcedureId, string ProcedureTitle, string Status,
    Guid? AssignedOfficerId, string? AssignedOfficerName, long AssignmentVersion, int? ProcedureCategoryId);
/// <summary>WF-ASSIGN-STRANDED-01: hồ sơ đang gắn cán bộ không còn xử lý được (bị khóa, rời phường, mất vai trò/lĩnh vực, đang nghỉ đã duyệt).</summary>
public sealed record StrandedApplication(Guid Id, string? ApplicationCode, string ProcedureTitle, string Status, Guid OfficerId, string? OfficerName,
    long AssignmentVersion, DateTime? DueAtUtc, string[] Reasons);
public sealed record StrandedReleaseInput(Guid[]? ApplicationIds, string? Reason);
/// <summary>Kết quả từng hồ sơ: Released=true thì đã về hàng chờ; Skipped là mã lý do bỏ qua.</summary>
public sealed record StrandedReleaseItem(Guid ApplicationId, bool Released, string? Skipped, string? Status, long? AssignmentVersion);
public sealed record StrandedReleaseResult(int Released, StrandedReleaseItem[] Items);
public interface IDispatchDirectory
{
    Task<DispatchOfficer[]> Officers(string token, CancellationToken ct);
}
public interface IDispatchService
{
    Task<WorkflowResult<object>> List(ReviewActor actor, DispatchListQuery query, CancellationToken ct);
    Task<WorkflowResult<DispatchCandidate[]>> Candidates(ReviewActor actor, Guid id, string token, CancellationToken ct);
    Task<WorkflowResult<AssignmentRecord>> Assign(ReviewActor actor, Guid id, DispatchAssignmentInput input, string token, CancellationToken ct);
    Task<WorkflowResult<AssignmentRecord[]>> History(ReviewActor actor, Guid id, CancellationToken ct);
    Task<WorkflowResult<StrandedApplication[]>> Stranded(ReviewActor actor, string token, CancellationToken ct);
    Task<WorkflowResult<StrandedReleaseResult>> ReleaseStranded(ReviewActor actor, StrandedReleaseInput input, string token, CancellationToken ct);
}
