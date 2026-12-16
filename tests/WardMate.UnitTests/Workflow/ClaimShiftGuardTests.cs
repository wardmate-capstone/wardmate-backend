using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

// WF-CLAIM-SHIFT-01: chỉ nhận hồ sơ mới khi đang trong ca; hồ sơ đã nhận vẫn xử lý ngoài ca/ngày nghỉ/ngày lễ.
public sealed class ClaimShiftGuardTests
{
    private static readonly Guid Officer = Guid.NewGuid(), Manager = Guid.NewGuid(), Target = Guid.NewGuid(), Citizen = Guid.NewGuid();
    private static readonly ReviewActor OfficerActor = new(Officer, true, "W01", FullName: "Cán bộ A");
    private static readonly ReviewActor ManagerActor = new(Manager, false, "W01", IsManager: true, FullName: "Lãnh đạo");

    private static ApplicationRecord Application(string status, Guid? assignee = null) => new()
    {
        UserId = Citizen, WardCode = "W01", Status = status, AssignedOfficerId = assignee,
        ProcedureTitle = "Thủ tục", FormData = "{}", Versions = { new ApplicationVersion { VersionNumber = 1, SnapshotData = "{}" } }
    };

    private sealed class Store(ApplicationRecord application) : IApplicationReviewStore
    {
        public Task<WorkflowResult<ReviewResultDto>> Mutate(Guid id, Func<ApplicationRecord, WorkflowResult<ReviewResultDto>> action, CancellationToken ct) =>
            Task.FromResult(action(application));
        public Task<ApplicationRecord?> Read(ReviewActor actor, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApplicationPage> ListAll(ReviewActor actor, OfficerListInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApplicationPage> Pending(ReviewActor actor, OfficerPendingInput input, CancellationToken ct) => throw new NotSupportedException();
        public Task<AssignmentSummaryDto> AssignmentSummary(ReviewActor actor, CancellationToken ct) => throw new NotSupportedException();
        public Task<OfficerActivityPage> Activity(ReviewActor actor, Guid officerId, OfficerActivityInput input, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Claim_outside_shift_returns_409_and_leaves_application_untouched()
    {
        var a = Application(ApplicationStates.Submitted);
        var guard = new FakeShiftGuard("NO_ACTIVE_SHIFT");
        var result = await new ReviewHandlers(new Store(a), TimeProvider.System, guard).Handle(new AssignOfficerCommand(OfficerActor, a.Id), default);

        Assert.Equal(409, result.Error?.Status);
        Assert.Equal("application.no_active_shift", result.Error?.Code);
        Assert.Equal(ApplicationStates.Submitted, a.Status);
        Assert.Null(a.AssignedOfficerId);
        Assert.Equal([Officer], guard.Checked);
    }

    [Fact]
    public async Task Claim_on_shift_moves_to_under_review()
    {
        var a = Application(ApplicationStates.Submitted);
        var result = await new ReviewHandlers(new Store(a), TimeProvider.System, new FakeShiftGuard()).Handle(new AssignOfficerCommand(OfficerActor, a.Id), default);

        Assert.Null(result.Error);
        Assert.Equal(ApplicationStates.UnderReview, a.Status);
        Assert.Equal(Officer, a.AssignedOfficerId);
    }

    [Fact]
    public async Task Already_assigned_application_is_processed_without_shift_check()
    {
        var a = Application(ApplicationStates.UnderReview, Officer);
        var guard = new FakeShiftGuard("NO_ACTIVE_SHIFT");
        var result = await new AssignmentHandlers(new Store(a), TimeProvider.System, guard)
            .Handle(new ReleaseApplicationCommand(OfficerActor, a.Id, new ReleaseApplicationInput("Trả lại để cán bộ khác xử lý")), default);

        Assert.Null(result.Error);
        Assert.Empty(guard.Checked);
    }

    [Fact]
    public async Task Manager_cannot_assign_to_officer_who_is_off_shift()
    {
        var a = Application(ApplicationStates.Submitted);
        var guard = new FakeShiftGuard("NO_ACTIVE_SHIFT");
        var command = new ManageAssigneeCommand(ManagerActor, a.Id, new ManageAssigneeInput(Target, "Giao hồ sơ trong ngày", 0), new OfficerTarget(Target, "Cán bộ B", "W01"));
        var result = await new AssignmentHandlers(new Store(a), TimeProvider.System, guard).Handle(command, default);

        Assert.Equal(422, result.Error?.Status);
        Assert.Equal("workflow.officer_unavailable", result.Error?.Code);
        Assert.Null(a.AssignedOfficerId);
        Assert.Equal([Target], guard.Checked);
    }

    [Fact]
    public async Task Real_guard_requires_active_shift_and_blocks_approved_leave()
    {
        var now = new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.FromHours(7)); // Thứ Bảy, không có ca
        using var db = new WorkflowDbContext(new DbContextOptionsBuilder<WorkflowDbContext>().UseInMemoryDatabase("ClaimShift_" + Guid.NewGuid()).Options);
        var guard = new OfficerShiftGuard(db, new MutableTime(now), Options.Create(new StaffingOptions()));

        Assert.Equal(["NO_ACTIVE_SHIFT"], await guard.ClaimBlockers(Officer, "W01", default));

        db.Shifts.Add(new OfficerShift { OfficerId = Officer, WardCode = "W01", StartsAtUtc = now.AddHours(-1).UtcDateTime, EndsAtUtc = now.AddHours(3).UtcDateTime });
        await db.SaveChangesAsync();
        Assert.Empty(await guard.ClaimBlockers(Officer, "W01", default));
        Assert.Equal(["NO_ACTIVE_SHIFT"], await guard.ClaimBlockers(Officer, "W02", default));

        db.Leaves.Add(new OfficerLeave { OfficerId = Officer, WardCode = "W01", Status = "APPROVED", StartsAtUtc = now.AddHours(-2).UtcDateTime, EndsAtUtc = now.AddHours(2).UtcDateTime });
        await db.SaveChangesAsync();
        Assert.Equal(["APPROVED_LEAVE"], await guard.ClaimBlockers(Officer, "W01", default));
    }
}
