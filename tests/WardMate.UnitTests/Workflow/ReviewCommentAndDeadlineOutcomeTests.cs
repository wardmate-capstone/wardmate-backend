using System.Text.Json;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

// AI-REVIEW-COMMENT-01 (nhận xét từ gợi ý AI) và DEADLINE-OUTCOME-01 (hồ sơ trễ hạn vẫn nhận ra sau khi đã sẵn sàng).
public sealed class ReviewCommentAndDeadlineOutcomeTests
{
    private static readonly Guid CitizenId = Guid.NewGuid(), OfficerId = Guid.NewGuid(), ChecklistId = Guid.NewGuid();
    private static readonly ReviewActor Officer = new(OfficerId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ");
    // Hạn: Thứ Hai 07/12/2026 16:30 giờ VN.
    private static readonly DateTime Due = new(2026, 12, 7, 9, 30, 0, DateTimeKind.Utc);

    private sealed class Store(ApplicationRecord record) : IApplicationReviewStore
    {
        public Task<WorkflowResult<ReviewResultDto>> Mutate(Guid id, Func<ApplicationRecord, WorkflowResult<ReviewResultDto>> action, CancellationToken ct) =>
            Task.FromResult(action(record));
        public Task<ApplicationRecord?> Read(ReviewActor actor, Guid id, CancellationToken ct) => Task.FromResult<ApplicationRecord?>(record);
        public Task<ApplicationPage> Pending(ReviewActor actor, OfficerPendingInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApplicationPage> ListAll(ReviewActor actor, OfficerListInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<AssignmentSummaryDto> AssignmentSummary(ReviewActor actor, CancellationToken ct) => throw new NotSupportedException();
        public Task<OfficerActivityPage> Activity(ReviewActor actor, Guid officerId, OfficerActivityInput input, CancellationToken ct) => throw new NotSupportedException();
    }

    private static ApplicationRecord Record()
    {
        var submitted = new DateTime(2026, 12, 1, 2, 0, 0, DateTimeKind.Utc);
        var record = new ApplicationRecord
        {
            Id = Guid.NewGuid(), ApplicationCode = "HS-TEST", UserId = CitizenId, WardCode = "W01", ProcedureId = Guid.NewGuid(),
            ProcedureTitle = "Đăng ký khai sinh", Status = ApplicationStates.Submitted, FormData = JsonSerializer.Serialize(new { hoTen = "A" }),
            SubmittedAt = submitted, FirstSubmittedAtUtc = submitted, CreatedAt = submitted, UpdatedAt = submitted,
            DeadlineStatus = "KNOWN", DueAtUtc = Due, DeadlinePolicySnapshot = JsonSerializer.Serialize(new ReviewDeadlinePolicy { Enabled = true }),
            Checklists = { new ApplicationChecklist { Id = ChecklistId, Code = "GCS", Title = "Giấy chứng sinh", IsRequired = true,
                Status = ChecklistStates.Completed, CreatedAt = submitted, UpdatedAt = submitted } }
        };
        record.Versions.Add(ApplicationSnapshots.Capture(record, CitizenId, submitted));
        return record;
    }

    private static async Task<(ApplicationRecord Record, ReviewHandlers Review, ConfirmDocumentReadinessHandler Readiness)> UnderReview(DateTimeOffset now)
    {
        var record = Record();
        var store = new Store(record);
        var clock = new MutableTime(now);
        var review = new ReviewHandlers(store, clock, FakeShiftGuard.OnShift);
        Assert.Null((await review.Handle(new AssignOfficerCommand(Officer, record.Id), default)).Error);
        return (record, review, new ConfirmDocumentReadinessHandler(store, clock));
    }

    private static AddCommentInput Comment(string targetId, string? source = CommentSources.AiSuggestion) =>
        new(1, "CHECKLIST_ITEM", targetId, "Giấy chứng sinh", "Đề nghị bổ sung Giấy chứng sinh.", source);

    [Fact]
    public async Task Officer_adds_ai_suggestions_in_one_batch_or_none()
    {
        var (record, review, _) = await UnderReview(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(7)));

        var bad = await review.Handle(new AddApplicationCommentsCommand(Officer, record.Id,
            new([Comment(ChecklistId.ToString()), Comment(Guid.NewGuid().ToString())])), default);
        Assert.Equal(400, bad.Error!.Status);
        Assert.Empty(record.Comments);                                          // không thêm dở dang

        var ok = await review.Handle(new AddApplicationCommentsCommand(Officer, record.Id,
            new([Comment(ChecklistId.ToString()), Comment(ChecklistId.ToString(), null)])), default);
        Assert.Null(ok.Error);
        Assert.Equal(new[] { CommentSources.AiSuggestion, CommentSources.Officer }, record.Comments.Select(c => c.Source));
        Assert.Equal(CommentSources.AiSuggestion, ApplicationSnapshots.ToDto(record.Comments[0], record.Versions).Source);
    }

    [Fact]
    public void Batch_validation_limits_size_and_source()
    {
        var validator = new AddApplicationCommentsValidator();
        var id = Guid.NewGuid();
        Assert.True(validator.Validate(new AddApplicationCommentsCommand(Officer, id, new([Comment(ChecklistId.ToString())]))).IsValid);
        Assert.False(validator.Validate(new AddApplicationCommentsCommand(Officer, id, new([Comment(ChecklistId.ToString(), "AI")]))).IsValid);
        Assert.False(validator.Validate(new AddApplicationCommentsCommand(Officer, id, new([]))).IsValid);
        Assert.False(validator.Validate(new AddApplicationCommentsCommand(Officer, id,
            new(Enumerable.Repeat(Comment(ChecklistId.ToString()), 21).ToArray()))).IsValid);
    }

    [Fact]
    public async Task Confirming_after_due_keeps_late_outcome_and_history()
    {
        // Thứ Ba 08/12 09:00: trễ 07:30–09:00 = 90 phút làm việc.
        var (record, _, readiness) = await UnderReview(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.FromHours(7)));
        var result = await readiness.Handle(new ConfirmDocumentReadinessCommand(Officer, record.Id), default);

        Assert.Null(result.Error);
        var dto = result.Value!.Application;
        Assert.Equal(ApplicationStates.DocumentsReady, dto.Status);
        Assert.Equal((DeadlineOutcomes.Late, (int?)90), (dto.DeadlineOutcome, dto.LateWorkingMinutes));
        Assert.Contains("Xác nhận sau hạn tiền kiểm (07/12/2026 16:30), trễ 1 giờ 30 phút làm việc.", dto.History.Single(h => h.ToStatus == ApplicationStates.DocumentsReady).Reason);
        Assert.Contains(JsonSerializer.Deserialize<DeadlineEvent[]>(record.DeadlineHistory)!, e => e.Action == "COMPLETED_LATE");
    }

    [Fact]
    public async Task Confirming_before_due_is_on_time()
    {
        var (record, _, readiness) = await UnderReview(new DateTimeOffset(2026, 12, 7, 16, 0, 0, TimeSpan.FromHours(7)));
        var dto = (await readiness.Handle(new ConfirmDocumentReadinessCommand(Officer, record.Id), default)).Value!.Application;
        Assert.Equal((DeadlineOutcomes.OnTime, (int?)null), (dto.DeadlineOutcome, dto.LateWorkingMinutes));
        Assert.DoesNotContain("sau hạn", dto.History.Single(h => h.ToStatus == ApplicationStates.DocumentsReady).Reason);
    }

    [Fact]
    public void Outcome_rules_and_list_filter_agree()
    {
        var now = new DateTime(2026, 12, 9, 2, 0, 0, DateTimeKind.Utc);
        ApplicationRecord Row(string status, DateTime? ready, DateTime? paused = null, string deadline = "KNOWN") => new()
        {
            Id = Guid.NewGuid(), Status = status, DeadlineStatus = deadline, DueAtUtc = deadline == "KNOWN" ? Due : null,
            DocumentsReadyAt = ready, DeadlinePausedAtUtc = paused
        };
        var rows = new Dictionary<string, ApplicationRecord>
        {
            [DeadlineOutcomes.OnTime] = Row("OFFICIALLY_RECEIVED", Due.AddHours(-1)),
            [DeadlineOutcomes.Late] = Row("OFFICIALLY_RECEIVED", Due.AddHours(20)),
            [DeadlineOutcomes.Overdue] = Row("NEED_REVISION", null, Due.AddHours(1)),     // tạm dừng sau hạn vẫn quá hạn
            [DeadlineOutcomes.Pending] = Row("NEED_REVISION", null, Due.AddHours(-1)),
            [DeadlineOutcomes.Closed] = Row("CANCELLED", null),
            [DeadlineOutcomes.Unknown] = Row("UNDER_REVIEW", null, deadline: "UNKNOWN"),
            [DeadlineOutcomes.NotApplicable] = Row("UNDER_REVIEW", null, deadline: "NOT_APPLICABLE")
        };
        foreach (var (expected, row) in rows)
        {
            Assert.Equal(expected, DeadlineOutcomes.Of(row.DeadlineStatus, row.DueAtUtc, row.DocumentsReadyAt, row.DeadlinePausedAtUtc, row.Status, now));
            Assert.Same(row, Assert.Single(ApplicationReviewStore.ByOutcome(rows.Values.AsQueryable(), expected.ToLowerInvariant(), now)));
        }
        var everLate = ApplicationReviewStore.ByOutcome(rows.Values.AsQueryable(), "LATE,OVERDUE", now).ToHashSet();
        Assert.Equal(new[] { rows[DeadlineOutcomes.Late], rows[DeadlineOutcomes.Overdue] }.ToHashSet(), everLate);
        Assert.Empty(ApplicationReviewStore.ByOutcome(rows.Values.AsQueryable(), "LATE,TRE", now));
        Assert.Equal(7, ApplicationReviewStore.ByOutcome(rows.Values.AsQueryable(), null, now).Count());
    }
}
