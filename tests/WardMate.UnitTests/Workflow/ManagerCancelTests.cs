using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WardMate.EventBus;
using WardMate.Services.AnalyticsSystem.Infrastructure;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;

namespace WardMate.UnitTests.Workflow;

// WF-MANAGER-CANCEL-01: Manager đóng hồ sơ tiền kiểm bị bỏ dở của phường mình.
public sealed class ManagerCancelTests
{
    private static readonly Guid Officer = Guid.NewGuid(), Manager = Guid.NewGuid(), Citizen = Guid.NewGuid();
    private static readonly ReviewActor ManagerActor = new(Manager, false, "W01", IsManager: true, FullName: "Lãnh đạo");
    private const string Reason = "Công dân không bổ sung giấy tờ";

    private static ApplicationRecord Application(string status, bool assigned = true) => new()
    {
        UserId = Citizen, WardCode = "W01", Status = status, ApplicationCode = "HS-1", ProcedureTitle = "Thủ tục", FormData = "{}",
        AssignedOfficerId = assigned ? Officer : null, AssignedOfficerName = assigned ? "Cán bộ A" : null, AssignmentVersion = 3
    };
    private static Task<WorkflowResult<ReviewResultDto>> Cancel(ApplicationRecord a, ReviewActor? actor = null, string? reason = Reason, long? version = null) =>
        new ManagerCancelHandler(new Store(a), TimeProvider.System).Handle(new(actor ?? ManagerActor, a.Id, new(reason, version)), default);

    [Theory]
    [InlineData(ApplicationStates.Submitted, false)]
    [InlineData(ApplicationStates.UnderReview, true)]
    [InlineData(ApplicationStates.NeedRevision, true)]
    public async Task Closes_open_case_with_reason_and_releases_officer(string status, bool assigned)
    {
        var a = Application(status, assigned);
        if (status == ApplicationStates.NeedRevision) a.DeadlinePausedAtUtc = DateTime.UtcNow.AddDays(-1);
        var result = await Cancel(a, reason: $"  {Reason} ");
        Assert.Null(result.Error);
        Assert.Equal(ApplicationStates.Cancelled, a.Status);
        var history = Assert.Single(a.History);
        Assert.Equal((status, Manager, Reason), (history.FromStatus, history.ChangedBy, history.Reason));
        Assert.Null(a.AssignedOfficerId);
        Assert.Null(a.DeadlinePausedAtUtc);
        if (assigned)
        {
            var released = Assert.Single(a.AssignmentHistory);
            Assert.Equal(("RELEASE", Officer, 4L), (released.Action, released.FromOfficerId!.Value, a.AssignmentVersion));
        }
        else Assert.Empty(a.AssignmentHistory);
        var citizenView = ApplicationDto.ForApplicant(a);
        Assert.Equal(("MANAGER", Reason), (citizenView.CancelledBy, citizenView.CancelReason));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("  abc   ")]
    public async Task Reason_is_required(string? reason)
    {
        var a = Application(ApplicationStates.UnderReview);
        var error = (await Cancel(a, reason: reason)).Error!;
        Assert.Equal((400, "invalid_input"), (error.Status, error.Code));
        Assert.Equal(400, (await Cancel(a, reason: new string('a', 501))).Error!.Status);
        Assert.Equal(ApplicationStates.UnderReview, a.Status);
    }

    [Fact]
    public async Task Other_ward_officer_and_own_case_are_forbidden()
    {
        ReviewActor[] actors = [ManagerActor with { WardCode = "W02" }, ManagerActor with { WardCode = null },
            new(Officer, true, "W01"), ManagerActor with { Id = Citizen }];
        foreach (var actor in actors)
        {
            var a = Application(ApplicationStates.UnderReview);
            var error = (await Cancel(a, actor)).Error!;
            Assert.Equal((403, "forbidden"), (error.Status, error.Code));
            Assert.Empty(a.History);
        }
    }

    [Theory]
    [InlineData(ApplicationStates.Draft)]
    [InlineData(ApplicationStates.DocumentsReady)]
    [InlineData(ApplicationStates.OfficiallyReceived)]
    [InlineData(ApplicationStates.Cancelled)]
    public async Task Other_statuses_cannot_be_closed(string status) =>
        Assert.Equal("application.invalid_status", (await Cancel(Application(status))).Error!.Code);

    [Fact]
    public async Task Stale_assignment_version_conflicts()
    {
        Assert.Equal("application.version_conflict", (await Cancel(Application(ApplicationStates.UnderReview), version: 2)).Error!.Code);
        Assert.Null((await Cancel(Application(ApplicationStates.UnderReview), version: 3)).Error);
    }

    [Fact]
    public async Task Citizen_cancellation_is_reported_as_citizen()
    {
        var a = Application(ApplicationStates.NeedRevision);
        a.History.Add(new() { ApplicationId = a.Id, FromStatus = a.Status, ToStatus = ApplicationStates.Cancelled, ChangedBy = Citizen, Reason = "Công dân hủy hồ sơ tiền kiểm." });
        a.Status = ApplicationStates.Cancelled;
        Assert.Equal("CITIZEN", ApplicationDto.From(a).CancelledBy);
        Assert.Null(ApplicationDto.From(Application(ApplicationStates.UnderReview)).CancelledBy);
        await using var db = Db();
        db.Applications.Add(a);
        WorkflowOutboxCapture.Capture(db);
        Assert.Null(Assert.Single(Events(db)).WardCloseReason);
    }

    [Fact]
    public async Task Only_the_citizen_is_notified_with_the_reason()
    {
        var a = Application(ApplicationStates.UnderReview);
        await Cancel(a);
        await using var db = Db();
        db.Applications.Add(a);
        WorkflowOutboxCapture.Capture(db);
        var e = Assert.Single(Events(db));   // không có sự kiện RELEASE cho hàng chờ phường
        Assert.Equal(("STATUS", "CANCELLED", Reason), (e.Kind, e.Status, e.WardCloseReason));
        Assert.True(WorkflowNotificationConsumer.Valid(e));
        Assert.True(NotificationInboxWorker.StatusRecipient(e, new RecipientContact(Citizen, "cd@example.test", null, false)));
        Assert.False(NotificationInboxWorker.StatusRecipient(e, new RecipientContact(Officer, "cb@example.test", "W01", true)));
        var n = NotificationInboxWorker.Create(e, Citizen, officer: false);
        Assert.Equal("Hồ sơ đã bị phường đóng", n.Title);
        Assert.Contains(Reason, n.Content);
    }

    private static WorkflowDbContext Db() => new(new DbContextOptionsBuilder<WorkflowDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static WorkflowEvent[] Events(WorkflowDbContext db) => db.Outbox.Local.Select(x => JsonSerializer.Deserialize<WorkflowEvent>(x.Payload)!).ToArray();

    private sealed class Store(ApplicationRecord application) : IApplicationReviewStore
    {
        public Task<WorkflowResult<ReviewResultDto>> Mutate(Guid id, Func<ApplicationRecord, WorkflowResult<ReviewResultDto>> action, CancellationToken ct) => Task.FromResult(action(application));
        public Task<ApplicationRecord?> Read(ReviewActor actor, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApplicationPage> ListAll(ReviewActor actor, OfficerListInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApplicationPage> Pending(ReviewActor actor, OfficerPendingInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<AssignmentSummaryDto> AssignmentSummary(ReviewActor actor, CancellationToken ct) => throw new NotSupportedException();
        public Task<OfficerActivityPage> Activity(ReviewActor actor, Guid officerId, OfficerActivityInput input, CancellationToken ct) => throw new NotSupportedException();
    }
}
