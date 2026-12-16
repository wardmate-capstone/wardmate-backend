using System.Text.Json;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

public sealed class OfficerTransferAccessTests
{
    private static readonly Guid CitizenId = Guid.NewGuid();
    private static readonly Guid Fd1Id = Guid.NewGuid();
    private static readonly Guid Fd2Id = Guid.NewGuid();
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid ChecklistId = Guid.NewGuid();

    private static readonly ReviewActor Fd1 = new(Fd1Id, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ Một cửa 1");
    private static readonly ReviewActor Fd2 = new(Fd2Id, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ Một cửa 2");
    private static readonly ReviewActor Manager = new(ManagerId, IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Lãnh đạo phường");

    private sealed class InMemoryReviewStore(ApplicationRecord record) : IApplicationReviewStore
    {
        public Task<WorkflowResult<ReviewResultDto>> Mutate(Guid id, Func<ApplicationRecord, WorkflowResult<ReviewResultDto>> action, CancellationToken ct) =>
            Task.FromResult(id == record.Id ? action(record) : WorkflowResult<ReviewResultDto>.Fail(404, "application.not_found", "Không tìm thấy hồ sơ."));

        public Task<ApplicationRecord?> Read(ReviewActor actor, Guid id, CancellationToken ct)
        {
            if (id != record.Id) return Task.FromResult<ApplicationRecord?>(null);
            var allowed = record.UserId == actor.Id
                || actor.CanReadWard && !string.IsNullOrEmpty(actor.WardCode) && record.WardCode == actor.WardCode && record.UserId != actor.Id;
            return Task.FromResult(allowed ? record : null);
        }

        public Task<ApplicationPage> Pending(ReviewActor actor, OfficerPendingInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApplicationPage> ListAll(ReviewActor actor, OfficerListInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<AssignmentSummaryDto> AssignmentSummary(ReviewActor actor, CancellationToken ct) => throw new NotSupportedException();
        public Task<OfficerActivityPage> Activity(ReviewActor actor, Guid officerId, OfficerActivityInput input, CancellationToken ct) => throw new NotSupportedException();
    }

    private static ApplicationRecord SubmittedApplication(string checklistStatus = ChecklistStates.Completed)
    {
        var now = new DateTime(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);
        var record = new ApplicationRecord
        {
            Id = Guid.NewGuid(),
            ApplicationCode = "HS-2026-TEST",
            UserId = CitizenId,
            WardCode = "W01",
            ProcedureId = Guid.NewGuid(),
            ProcedureTitle = "Xác nhận cư trú",
            Status = ApplicationStates.Submitted,
            FormData = JsonSerializer.Serialize(new { hoTen = "Nguyễn Văn Dân" }),
            SubmittedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            Checklists =
            {
                new ApplicationChecklist
                {
                    Id = ChecklistId,
                    Code = "CCCD",
                    Title = "Bản sao CCCD",
                    IsRequired = true,
                    Status = checklistStatus,
                    CreatedAt = now,
                    UpdatedAt = now
                }
            }
        };
        record.Versions.Add(ApplicationSnapshots.Capture(record, CitizenId, now));
        return record;
    }

    [Fact]
    public async Task Transfer_FD1_to_FD2_blocks_old_FD1_writes_with_403_while_preserving_read_and_comments_for_FD2()
    {
        var clock = new MutableTime(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.FromHours(7)));
        var record = SubmittedApplication();
        var store = new InMemoryReviewStore(record);
        var review = new ReviewHandlers(store, clock, FakeShiftGuard.OnShift);
        var readiness = new ConfirmDocumentReadinessHandler(store, clock);
        var assignments = new AssignmentHandlers(store, clock, FakeShiftGuard.OnShift);

        // 1. FD1 nhận hồ sơ (CLAIM) và thêm 1 nhận xét
        var claimed = await review.Handle(new AssignOfficerCommand(Fd1, record.Id), default);
        Assert.Null(claimed.Error);
        Assert.Equal(Fd1Id, record.AssignedOfficerId);
        Assert.Equal(ApplicationStates.UnderReview, record.Status);

        clock.Advance(TimeSpan.FromMinutes(5));
        var commentTime = clock.GetUtcNow().UtcDateTime;
        var commented = await review.Handle(new AddApplicationCommentCommand(
            Fd1, record.Id, new(1, "FORM_FIELD", "/formData/hoTen", "Họ tên", "Cần ghi rõ chữ in hoa")), default);
        Assert.Null(commented.Error);
        var fd1Comment = Assert.Single(record.Comments);
        var historyBeforeTransfer = record.History.Count;

        // 2. Manager điều phối chuyển hồ sơ sang FD2
        clock.Advance(TimeSpan.FromMinutes(10));
        var transferred = await assignments.Handle(new ManageAssigneeCommand(
            Manager, record.Id, new(Fd2Id, "Bàn giao ca tiếp theo", record.AssignmentVersion),
            new(Fd2Id, Fd2.FullName, "W01")), default);
        Assert.Null(transferred.Error);
        Assert.Equal(Fd2Id, record.AssignedOfficerId);
        Assert.Equal(2, record.AssignmentVersion);

        // 3. Cả FD1 (cùng phường) và FD2 đều đọc được hồ sơ với assignedOfficerId=FD2 và lịch sử + nhận xét FD1 nguyên vẹn
        var fd1Read = await store.Read(Fd1, record.Id, default);
        var fd2Read = await store.Read(Fd2, record.Id, default);
        Assert.NotNull(fd1Read);
        Assert.NotNull(fd2Read);
        Assert.Equal(Fd2Id, fd1Read.AssignedOfficerId);
        Assert.Equal(2, fd1Read.AssignmentVersion);
        Assert.Equal(["CLAIM", "TRANSFER"], fd1Read.AssignmentHistory.OrderBy(x => x.CreatedAt).Select(x => x.Action).ToArray());

        var fd2Comments = await review.Handle(new GetApplicationCommentsQuery(Fd2, record.Id), default);
        Assert.Null(fd2Comments.Error);
        var preserved = Assert.Single(fd2Comments.Value!);
        Assert.Equal(fd1Comment.Id, preserved.Id);
        Assert.Equal(Fd1Id, preserved.OfficerId);
        Assert.Equal("Cần ghi rõ chữ in hoa", preserved.CommentText);
        Assert.Equal(commentTime, preserved.CreatedAt);

        // 4. Phiên FD1 cũ thử ghi các thao tác -> đều trả 403 application.forbidden, không đổi dữ liệu hay trạng thái
        var fd1AddComment = await review.Handle(new AddApplicationCommentCommand(
            Fd1, record.Id, new(1, "CHECKLIST_ITEM", ChecklistId.ToString(), "CCCD", "Ghi đè sau chuyển")), default);
        Assert.Equal(403, fd1AddComment.Error!.Status);
        Assert.Equal("application.forbidden", fd1AddComment.Error.Code);

        var fd1Withdraw = await review.Handle(new WithdrawCommentCommand(
            Fd1, record.Id, fd1Comment.Id, new("FD1 cố rút sau chuyển")), default);
        Assert.Equal(403, fd1Withdraw.Error!.Status);
        Assert.Equal("application.forbidden", fd1Withdraw.Error.Code);

        var fd1Revision = await review.Handle(new RequestRevisionCommand(
            Fd1, record.Id, new("FD1 cố yêu cầu bổ sung")), default);
        Assert.Equal(403, fd1Revision.Error!.Status);
        Assert.Equal("application.forbidden", fd1Revision.Error.Code);

        var fd1Ready = await readiness.Handle(new ConfirmDocumentReadinessCommand(Fd1, record.Id), default);
        Assert.Equal(403, fd1Ready.Error!.Status);
        Assert.Equal("application.forbidden", fd1Ready.Error.Code);

        Assert.Single(record.Comments);
        Assert.Equal("OPEN", fd1Comment.Status);
        Assert.Equal(ApplicationStates.UnderReview, record.Status);
        Assert.Equal(historyBeforeTransfer, record.History.Count);

        // 5. FD2 tiếp tục xử lý: thêm nhận xét mới và yêu cầu bổ sung thành công
        var fd2Add = await review.Handle(new AddApplicationCommentCommand(
            Fd2, record.Id, new(1, "CHECKLIST_ITEM", ChecklistId.ToString(), "Bản sao CCCD", "Ảnh hơi mờ góc")), default);
        Assert.Null(fd2Add.Error);
        Assert.Equal(2, record.Comments.Count);

        var fd2Rev = await review.Handle(new RequestRevisionCommand(
            Fd2, record.Id, new("Vui lòng bổ sung lại họ tên và ảnh CCCD rõ nét")), default);
        Assert.Null(fd2Rev.Error);
        Assert.Equal(ApplicationStates.NeedRevision, record.Status);
    }

    [Fact]
    public async Task FD2_can_withdraw_FD1_comment_and_confirm_readiness()
    {
        var clock = new MutableTime(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.FromHours(7)));
        var record = SubmittedApplication();
        var store = new InMemoryReviewStore(record);
        var review = new ReviewHandlers(store, clock, FakeShiftGuard.OnShift);
        var readiness = new ConfirmDocumentReadinessHandler(store, clock);
        var assignments = new AssignmentHandlers(store, clock, FakeShiftGuard.OnShift);

        await review.Handle(new AssignOfficerCommand(Fd1, record.Id), default);
        await review.Handle(new AddApplicationCommentCommand(
            Fd1, record.Id, new(1, "FORM_FIELD", "/formData/hoTen", "Họ tên", "Kiểm tra lại")), default);
        var commentId = record.Comments.Single().Id;

        await assignments.Handle(new ManageAssigneeCommand(
            Manager, record.Id, new(Fd2Id, "Chuyển cho cán bộ FD2", record.AssignmentVersion),
            new(Fd2Id, Fd2.FullName, "W01")), default);

        var withdrawn = await review.Handle(new WithdrawCommentCommand(
            Fd2, record.Id, commentId, new("Đã đối chiếu bản giấy hợp lệ")), default);
        Assert.Null(withdrawn.Error);
        Assert.Equal("WITHDRAWN", record.Comments.Single().Status);

        var ready = await readiness.Handle(new ConfirmDocumentReadinessCommand(Fd2, record.Id), default);
        Assert.Null(ready.Error);
        Assert.Equal(ApplicationStates.DocumentsReady, record.Status);
    }
}
