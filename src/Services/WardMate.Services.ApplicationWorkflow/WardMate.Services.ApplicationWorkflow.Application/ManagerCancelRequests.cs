using MediatR;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed record ManagerCancelInput(string? Reason, long? ExpectedAssignmentVersion = null);
public sealed record ManagerCancelCommand(ReviewActor Actor, Guid Id, ManagerCancelInput Input) : IRequest<WorkflowResult<ReviewResultDto>>;

/// <summary>
/// WF-MANAGER-CANCEL-01 (chủ dự án duyệt 23/12/2026): Manager đóng hồ sơ tiền kiểm bị bỏ dở của phường mình.
/// Đây là kết thúc tiền kiểm, không phải quyết định từ chối hành chính.
/// </summary>
public sealed class ManagerCancelHandler(IApplicationReviewStore store, TimeProvider clock) : IRequestHandler<ManagerCancelCommand, WorkflowResult<ReviewResultDto>>
{
    private static WorkflowResult<ReviewResultDto> Fail(int status, string code, string text) => WorkflowResult<ReviewResultDto>.Fail(status, code, text);

    public Task<WorkflowResult<ReviewResultDto>> Handle(ManagerCancelCommand r, CancellationToken ct)
    {
        if (!AssignmentHandlers.ValidReason(r.Input.Reason))
            return Task.FromResult(Fail(400, "invalid_input", "Lý do đóng hồ sơ phải có 5–500 ký tự."));
        return store.Mutate(r.Id, a =>
        {
            if (!r.Actor.IsManager || string.IsNullOrWhiteSpace(r.Actor.WardCode) || a.WardCode != r.Actor.WardCode || a.UserId == r.Actor.Id)
                return Fail(403, "forbidden", "Chỉ Quản lý của phường tiếp nhận được đóng hồ sơ này.");
            if (!DeadlineOutcomes.OpenStatuses.Contains(a.Status))
                return Fail(409, "application.invalid_status", "Chỉ đóng được hồ sơ SUBMITTED, UNDER_REVIEW hoặc NEED_REVISION.");
            if (r.Input.ExpectedAssignmentVersion is { } version && version != a.AssignmentVersion)
                return Fail(409, "application.version_conflict", "Phân công hồ sơ đã thay đổi. Hãy tải lại hồ sơ.");
            var now = clock.GetUtcNow().UtcDateTime;
            var reason = r.Input.Reason!.Trim();
            a.History.Add(new() { ApplicationId = a.Id, FromStatus = a.Status, ToStatus = ApplicationStates.Cancelled, ChangedBy = r.Actor.Id, Reason = reason, CreatedAt = now });
            ReviewDeadline.CancelPause(a, now, r.Actor.Id);
            a.Status = ApplicationStates.Cancelled; a.UpdatedAt = now;
            if (a.AssignedOfficerId is not null) AssignmentHandlers.Record(a, "RELEASE", r.Actor.Id, r.Actor.FullName, null, null, reason, now);
            return WorkflowResult<ReviewResultDto>.Ok(new(ApplicationDto.From(a), a.AssignedOfficerId, a.ResubmitCount, a.Versions.Select(x => x.VersionNumber).DefaultIfEmpty().Max()));
        }, ct);
    }
}
