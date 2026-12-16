using System.Text.Json.Nodes;
using MediatR;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed class ReviewHandlers(IApplicationReviewStore store, TimeProvider clock, IOfficerShiftGuard shiftGuard) :
    IRequestHandler<AssignOfficerCommand, WorkflowResult<ReviewResultDto>>,
    IRequestHandler<AddApplicationCommentCommand, WorkflowResult<ReviewResultDto>>,
    IRequestHandler<AddApplicationCommentsCommand, WorkflowResult<ReviewResultDto>>,
    IRequestHandler<RequestRevisionCommand, WorkflowResult<ReviewResultDto>>,
    IRequestHandler<WithdrawCommentCommand, WorkflowResult<ReviewResultDto>>,
    IRequestHandler<ResubmitApplicationCommand, WorkflowResult<ReviewResultDto>>,
    IRequestHandler<GetOfficerPendingApplicationsPagedQuery, ApplicationPage>,
    IRequestHandler<GetOfficerApplicationsPagedQuery, ApplicationPage>,
    IRequestHandler<GetApplicationCommentsQuery, WorkflowResult<CommentDto[]>>,
    IRequestHandler<GetApplicationVersionsQuery, WorkflowResult<VersionDto[]>>,
    IRequestHandler<CompareApplicationVersionsQuery, WorkflowResult<FieldDiffDto[]>>
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    // A withdrawn comment never became a revision request; the applicant does not see it or its internal reason.
    private static IEnumerable<ApplicationComment> Visible(ApplicationRecord a, ReviewActor actor) =>
        a.UserId == actor.Id ? a.Comments.Where(x => x.Status != "WITHDRAWN") : a.Comments;
    private static WorkflowResult<ReviewResultDto> Ok(ApplicationRecord a) => WorkflowResult<ReviewResultDto>.Ok(
        new(ApplicationDto.From(a), a.AssignedOfficerId, a.ResubmitCount, a.Versions.Max(x => x.VersionNumber)));
    private static WorkflowResult<ReviewResultDto> Fail(int status, string code, string message) =>
        WorkflowResult<ReviewResultDto>.Fail(status, "application." + code, message);
    private static bool Assigned(ApplicationRecord a, ReviewActor actor) => actor.CanMutate && !string.IsNullOrEmpty(actor.WardCode) && a.WardCode == actor.WardCode && a.AssignedOfficerId == actor.Id && a.UserId != actor.Id;
    private static void Transition(ApplicationRecord a, string state, Guid actor, DateTime now, string? reason = null)
    {
        a.History.Add(new() { ApplicationId = a.Id, FromStatus = a.Status, ToStatus = state, ChangedBy = actor, Reason = reason, CreatedAt = now });
        a.Status = state; a.UpdatedAt = now;
    }
    public async Task<WorkflowResult<ReviewResultDto>> Handle(AssignOfficerCommand r, CancellationToken ct)
    {
        // WF-CLAIM-SHIFT-01: chỉ chặn bước nhận hồ sơ mới; các thao tác trên hồ sơ đã nhận không kiểm tra ca.
        if (r.Actor.CanMutate && !string.IsNullOrEmpty(r.Actor.WardCode) &&
            (await shiftGuard.ClaimBlockers(r.Actor.Id, r.Actor.WardCode, ct)).Length > 0)
            return Fail(409, OfficerShiftMessages.SelfCode, OfficerShiftMessages.Self);
        return await Claim(r, ct);
    }

    private Task<WorkflowResult<ReviewResultDto>> Claim(AssignOfficerCommand r, CancellationToken ct) => store.Mutate(r.Id, a =>
    {
        if (!r.Actor.CanMutate || string.IsNullOrEmpty(r.Actor.WardCode) || a.WardCode != r.Actor.WardCode || a.UserId == r.Actor.Id) return Fail(403, "forbidden", "Bạn không được thẩm định hồ sơ này.");
        if (a.Status != ApplicationStates.Submitted || (a.AssignedOfficerId is not null && a.AssignedOfficerId != r.Actor.Id))
            return Fail(409, "invalid_status", "Hồ sơ không còn chờ tiếp nhận hoặc đã có cán bộ khác thụ lý.");
        if (a.Versions.Count == 0) return Fail(409, "snapshot_missing", "Hồ sơ cũ chưa có snapshot nộp; cần kiểm tra dữ liệu trước khi thụ lý.");
        AssignmentHandlers.Record(a, "CLAIM", r.Actor.Id, r.Actor.FullName, r.Actor.Id, r.Actor.FullName, null, Now);
        Transition(a, ApplicationStates.UnderReview, r.Actor.Id, Now);
        return Ok(a);
    }, ct);

    public Task<WorkflowResult<ReviewResultDto>> Handle(AddApplicationCommentCommand r, CancellationToken ct) =>
        store.Mutate(r.Id, a => AddComments(a, r.Actor, [r.Input]), ct);

    // AI-REVIEW-COMMENT-01: thêm nhiều nhận xét trong một lần lưu; một mục sai thì không thêm mục nào.
    public Task<WorkflowResult<ReviewResultDto>> Handle(AddApplicationCommentsCommand r, CancellationToken ct) =>
        store.Mutate(r.Id, a => AddComments(a, r.Actor, r.Input.Comments), ct);

    private WorkflowResult<ReviewResultDto> AddComments(ApplicationRecord a, ReviewActor actor, IReadOnlyList<AddCommentInput> inputs)
    {
        if (!Assigned(a, actor)) return Fail(403, "forbidden", "Chỉ cán bộ đang thụ lý được bắt lỗi hồ sơ.");
        if (a.Status != ApplicationStates.UnderReview) return Fail(409, "invalid_status", "Chỉ bắt lỗi hồ sơ đang UNDER_REVIEW.");
        var version = a.Versions.MaxBy(x => x.VersionNumber)!;
        if (inputs.Any(i => i.VersionNumber != version.VersionNumber)) return Fail(409, "version_conflict", "Phiên bản đã thay đổi. Vui lòng tải lại hồ sơ.");
        var fields = ApplicationSnapshots.Flatten(JsonNode.Parse(version.SnapshotData)!["formData"]);
        foreach (var input in inputs)
        {
            var validTarget = input.TargetType == "FORM_FIELD"
                ? fields.ContainsKey(input.TargetId)
                : Guid.TryParse(input.TargetId, out var checklistId) && a.Checklists.Any(x => x.Id == checklistId);
            if (!validTarget) return Fail(400, "invalid_target", $"Ô dữ liệu hoặc mục checklist \"{input.FieldLabel}\" không có trong phiên bản hiện tại.");
        }
        var now = Now;
        foreach (var input in inputs)
            a.Comments.Add(new() { ApplicationId = a.Id, ApplicationVersionId = version.Id, OfficerId = actor.Id,
                TargetType = input.TargetType, TargetId = input.TargetType == "CHECKLIST_ITEM" ? Guid.Parse(input.TargetId).ToString() : input.TargetId,
                FieldLabel = input.FieldLabel.Trim(), CommentText = input.CommentText.Trim(), Source = input.Source ?? CommentSources.Officer,
                CreatedAt = now, UpdatedAt = now });
        a.UpdatedAt = now;
        return Ok(a);
    }

    // The current assignee may withdraw any OPEN comment of the current version, including one left by a previous officer
    // before TRANSFER/RELEASE, so readiness is not blocked by findings nobody owns any more. Text and author stay as evidence.
    public Task<WorkflowResult<ReviewResultDto>> Handle(WithdrawCommentCommand r, CancellationToken ct) => store.Mutate(r.Id, a =>
    {
        if (!Assigned(a, r.Actor)) return Fail(403, "forbidden", "Chỉ cán bộ đang thụ lý được rút nhận xét.");
        if (a.Status != ApplicationStates.UnderReview) return Fail(409, "invalid_status", "Chỉ rút nhận xét khi hồ sơ đang UNDER_REVIEW.");
        var comment = a.Comments.SingleOrDefault(x => x.Id == r.CommentId);
        if (comment is null) return Fail(404, "comment_not_found", "Không tìm thấy nhận xét của hồ sơ.");
        var version = a.Versions.MaxBy(x => x.VersionNumber)!;
        if (comment.ApplicationVersionId != version.Id || comment.Status != "OPEN")
            return Fail(409, "comment_not_open", "Chỉ rút được nhận xét OPEN của phiên bản hiện tại. Tải lại danh sách nhận xét.");
        var now = Now;
        comment.Withdraw(r.Actor.Id, r.Input.Reason, now);
        a.UpdatedAt = now;
        return Ok(a);
    }, ct);

    public Task<WorkflowResult<ReviewResultDto>> Handle(RequestRevisionCommand r, CancellationToken ct) => store.Mutate(r.Id, a =>
    {
        if (!Assigned(a, r.Actor)) return Fail(403, "forbidden", "Chỉ cán bộ đang thụ lý được yêu cầu sửa.");
        if (a.Status != ApplicationStates.UnderReview) return Fail(409, "invalid_status", "Hồ sơ phải đang UNDER_REVIEW.");
        var version = a.Versions.MaxBy(x => x.VersionNumber)!;
        if (!a.Comments.Any(x => x.ApplicationVersionId == version.Id && x.Status == "OPEN"))
            return Fail(409, "comments_required", "Cần ít nhất một nhận xét OPEN trên phiên bản hiện tại.");
        a.Notes = r.Input.Reason.Trim();
        var now = Now;
        ReviewDeadline.Pause(a, now, r.Actor.Id);
        Transition(a, ApplicationStates.NeedRevision, r.Actor.Id, now, a.Notes);
        return Ok(a);
    }, ct);

    /// <summary>WF-ASSIGN-RESUBMIT-01: lý do hệ thống ghi vào lịch sử phân công khi gỡ cán bộ đang nghỉ lúc công dân nộp lại.</summary>
    public const string ResubmitReleaseReason = "Hệ thống gỡ cán bộ khi công dân nộp lại: cán bộ phụ trách đang trong thời gian nghỉ đã duyệt.";
    public const string SystemActorName = "Hệ thống";
    public async Task<WorkflowResult<ReviewResultDto>> Handle(ResubmitApplicationCommand r, CancellationToken ct)
    {
        // Đọc trước (ngoài khóa hồ sơ); trong khóa chỉ gỡ nếu hồ sơ vẫn do đúng cán bộ đó phụ trách.
        var onLeave = await shiftGuard.AssigneeOnLeave(r.Id, ct);
        return await Resubmit(r, onLeave, ct);
    }
    private Task<WorkflowResult<ReviewResultDto>> Resubmit(ResubmitApplicationCommand r, Guid? onLeave, CancellationToken ct) => store.Mutate(r.Id, a =>
    {
        if (a.UserId != r.UserId) return Fail(404, "not_found", "Không tìm thấy hồ sơ của bạn.");
        if (a.Status != ApplicationStates.NeedRevision) return Fail(409, "invalid_status", "Chỉ được nộp lại hồ sơ NEED_REVISION.");
        var version = a.Versions.MaxBy(x => x.VersionNumber)!;
        if (version.VersionNumber != r.Input.ExpectedVersionNumber) return Fail(409, "version_conflict", "Phiên bản đã thay đổi. Vui lòng tải lại hồ sơ.");
        if (r.Input.Checklists.Length != a.Checklists.Count || !r.Input.Checklists.Select(x => x.Id).ToHashSet().SetEquals(a.Checklists.Select(x => x.Id)))
            return Fail(400, "invalid_checklist", "Phải gửi đủ các mục checklist thuộc hồ sơ, không thêm hoặc bỏ mục.");
        var inputs = r.Input.Checklists.ToDictionary(x => x.Id);
        var missing = a.Checklists.Where(x => x.IsRequired && inputs[x.Id].Status != ChecklistStates.Completed)
            .Select(x => new { x.Id, x.Code, x.Title }).ToArray();
        if (missing.Length > 0) return WorkflowResult<ReviewResultDto>.Fail(422, "application.checklist_incomplete", "Vui lòng hoàn tất checklist bắt buộc.", missing);
        var now = Now;
        a.FormData = r.Input.FormData.GetRawText();
        foreach (var item in a.Checklists)
        {
            var input = inputs[item.Id]; item.Status = input.Status; item.FileUrl = input.FileUrl; item.Note = input.Note; item.UpdatedAt = now;
        }
        a.ResubmitCount++;
        a.SubmittedAt = now;
        a.SnapshotApplicantName(r.ApplicantName);
        ReviewDeadline.Resume(a, now, r.UserId);
        a.Versions.Add(ApplicationSnapshots.Capture(a, r.UserId, now));
        foreach (var comment in a.Comments.Where(x => x.Status == "OPEN" && x.ApplicationVersionId == version.Id))
        { comment.Status = "RESOLVED"; comment.UpdatedAt = now; }
        // WF-ASSIGN-RESUBMIT-01: cán bộ cũ đang nghỉ đã duyệt → trả hồ sơ về hàng chờ chung để Manager được báo (NOTIFY-RESUBMIT-01).
        if (onLeave is { } absent && a.AssignedOfficerId == absent)
            AssignmentHandlers.Record(a, "RELEASE", Guid.Empty, SystemActorName, null, null, ResubmitReleaseReason, now);
        Transition(a, ApplicationStates.Submitted, r.UserId, now, "Công dân nộp lại hồ sơ đã chỉnh sửa.");
        return WorkflowResult<ReviewResultDto>.Ok(new(ApplicationDto.ForApplicant(a), a.AssignedOfficerId, a.ResubmitCount, a.Versions.Max(x => x.VersionNumber)));
    }, ct);

    public Task<ApplicationPage> Handle(GetOfficerPendingApplicationsPagedQuery r, CancellationToken ct) => store.Pending(r.Actor, r.Input, ct);
    public Task<ApplicationPage> Handle(GetOfficerApplicationsPagedQuery r, CancellationToken ct) => store.ListAll(r.Actor, r.Input, ct);
    public async Task<WorkflowResult<CommentDto[]>> Handle(GetApplicationCommentsQuery r, CancellationToken ct)
    {
        var a = await store.Read(r.Actor, r.Id, ct);
        if (a is null) return WorkflowResult<CommentDto[]>.Fail(404, "application.not_found", "Không tìm thấy hồ sơ trong phạm vi truy cập.");
        if (r.VersionNumber is not null && !a.Versions.Any(x => x.VersionNumber == r.VersionNumber))
            return WorkflowResult<CommentDto[]>.Fail(404, "application.version_not_found", "Không tìm thấy phiên bản.");
        return WorkflowResult<CommentDto[]>.Ok(Visible(a, r.Actor).Select(x => ApplicationSnapshots.ToDto(x, a.Versions))
            .Where(x => (r.VersionNumber is null || x.VersionNumber == r.VersionNumber) && (r.Status is null || x.Status == r.Status))
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToArray());
    }
    public async Task<WorkflowResult<VersionDto[]>> Handle(GetApplicationVersionsQuery r, CancellationToken ct)
    {
        var a = await store.Read(r.Actor, r.Id, ct);
        return a is null ? WorkflowResult<VersionDto[]>.Fail(404, "application.not_found", "Không tìm thấy hồ sơ trong phạm vi truy cập.")
            : WorkflowResult<VersionDto[]>.Ok(a.Versions.OrderBy(x => x.VersionNumber).Select(x => new VersionDto(x.Id, x.VersionNumber,
                x.SubmittedBy, x.SubmittedAt, System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(x.SnapshotData))).ToArray());
    }
    public async Task<WorkflowResult<FieldDiffDto[]>> Handle(CompareApplicationVersionsQuery r, CancellationToken ct)
    {
        var a = await store.Read(r.Actor, r.Id, ct);
        if (a is null) return WorkflowResult<FieldDiffDto[]>.Fail(404, "application.not_found", "Không tìm thấy hồ sơ trong phạm vi truy cập.");
        var from = a.Versions.SingleOrDefault(x => x.VersionNumber == r.FromVersionNumber);
        var to = a.Versions.SingleOrDefault(x => x.VersionNumber == r.ToVersionNumber);
        if (from is null || to is null) return WorkflowResult<FieldDiffDto[]>.Fail(404, "application.version_not_found", "Không tìm thấy phiên bản của hồ sơ.");
        var comments = Visible(a, r.Actor).Where(x => x.ApplicationVersionId == from.Id || x.ApplicationVersionId == to.Id)
            .Select(x => ApplicationSnapshots.ToDto(x, a.Versions)).ToArray();
        return WorkflowResult<FieldDiffDto[]>.Ok(ApplicationSnapshots.Compare(from, to, comments));
    }
}


