using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

// WF-ASSIGN-RESUBMIT-01 (nộp lại khi cán bộ cũ đang nghỉ) và WF-ASSIGN-STRANDED-01 (Manager xem/gỡ hàng loạt hồ sơ kẹt ở cán bộ không còn xử lý được).
public sealed class StrandedAssignmentTests
{
    private static readonly Guid Active = Guid.NewGuid(), Locked = Guid.NewGuid(), Moved = Guid.NewGuid(), OnLeave = Guid.NewGuid(), Citizen = Guid.NewGuid();
    private static readonly ReviewActor Manager = new(Guid.NewGuid(), false, "W01", IsManager: true, FullName: "Lãnh đạo");

    private sealed class Directory : IDispatchDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult<DispatchOfficer[]>(
        [
            new(Active, "Cán bộ A", true, "W01", ["FRONT_DESK_OFFICER"], [1], ["workflow.assign"]),
            new(Locked, "Cán bộ B", false, "W01", ["FRONT_DESK_OFFICER"], [1], ["workflow.assign"]),
            new(OnLeave, "Cán bộ D", true, "W01", ["FRONT_DESK_OFFICER"], [1], ["workflow.assign"]),
        ]); // Moved không còn trong danh sách phường.
    }
    private sealed class Catalog : IProcedureCatalogClient
    {
        public Task<WorkflowResult<ProcedureSnapshot>> Get(Guid procedureId, CancellationToken ct) => throw new NotSupportedException();
    }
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

    private static WorkflowDbContext CreateDb() => new(new DbContextOptionsBuilder<WorkflowDbContext>()
        .UseInMemoryDatabase("Stranded_" + Guid.NewGuid())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
    private static DispatchService Service(WorkflowDbContext db) =>
        new(db, new Directory(), new Catalog(), TimeProvider.System, Options.Create(new StaffingOptions()));

    private static ApplicationRecord App(string status, Guid? officer, string code) => new()
    {
        UserId = Citizen, WardCode = "W01", Status = status, AssignedOfficerId = officer, AssignedOfficerName = officer is null ? null : "Cán bộ",
        ApplicationCode = code, ProcedureTitle = "Thủ tục", FormData = "{}", CategoryId = 1, AssignmentVersion = 3,
        Versions = { new ApplicationVersion { VersionNumber = 1, SnapshotData = "{}" } }
    };

    private static async Task<(WorkflowDbContext Db, Dictionary<string, ApplicationRecord> Apps)> Seed()
    {
        var db = CreateDb();
        var apps = new Dictionary<string, ApplicationRecord>
        {
            ["active"] = App(ApplicationStates.UnderReview, Active, "HS-1"),
            ["locked"] = App(ApplicationStates.UnderReview, Locked, "HS-2"),
            ["moved"] = App(ApplicationStates.Submitted, Moved, "HS-3"),
            ["leave"] = App(ApplicationStates.NeedRevision, OnLeave, "HS-4"),
            ["ready"] = App(ApplicationStates.DocumentsReady, Locked, "HS-5"),
            ["done"] = App(ApplicationStates.OfficiallyReceived, Locked, "HS-6"),
            ["pool"] = App(ApplicationStates.Submitted, null, "HS-7"),
        };
        db.Applications.AddRange(apps.Values);
        var now = DateTime.UtcNow;
        db.Leaves.Add(new OfficerLeave { OfficerId = OnLeave, WardCode = "W01", Status = "APPROVED", StartsAtUtc = now.AddDays(-1), EndsAtUtc = now.AddDays(1), Reason = "Nghỉ" });
        await db.SaveChangesAsync();
        return (db, apps);
    }

    [Fact]
    public void Stranded_reasons_ignore_shift_and_cover_lock_ward_role_category_leave()
    {
        var ok = new DispatchOfficer(Active, "A", true, "W01", ["FRONT_DESK_OFFICER"], [1]);
        Assert.Empty(DispatchService.StrandedReasons(ok, "W01", 1, onLeave: false));
        Assert.Equal(["NOT_IN_WARD"], DispatchService.StrandedReasons(null, "W01", 1, false));
        Assert.Equal(["ACCOUNT_INACTIVE"], DispatchService.StrandedReasons(ok with { IsActive = false }, "W01", 1, false));
        Assert.Equal(["WARD_MISMATCH"], DispatchService.StrandedReasons(ok with { WardCode = "W02" }, "W01", 1, false));
        Assert.Equal(["ROLE_MISMATCH"], DispatchService.StrandedReasons(ok with { Roles = ["CITIZEN"] }, "W01", 1, false));
        Assert.Equal(["CATEGORY_MISMATCH"], DispatchService.StrandedReasons(ok, "W01", 2, false));
        Assert.Empty(DispatchService.StrandedReasons(ok, "W01", null, false));
        Assert.Equal(["APPROVED_LEAVE"], DispatchService.StrandedReasons(ok, "W01", 1, onLeave: true));
    }

    [Fact]
    public async Task Manager_lists_only_held_applications_of_unavailable_officers()
    {
        var (db, apps) = await Seed();
        using var _ = db;
        var result = await Service(db).Stranded(Manager, "token", default);

        Assert.Null(result.Error);
        var byCode = result.Value!.ToDictionary(x => x.ApplicationCode!);
        Assert.Equal(["HS-2", "HS-3", "HS-4", "HS-5"], byCode.Keys.Order());
        Assert.Equal(["ACCOUNT_INACTIVE"], byCode["HS-2"].Reasons);
        Assert.Equal(["NOT_IN_WARD"], byCode["HS-3"].Reasons);
        Assert.Equal(["APPROVED_LEAVE"], byCode["HS-4"].Reasons);
        Assert.Equal(403, (await Service(db).Stranded(Manager with { IsManager = false }, "token", default)).Error?.Status);
    }

    [Fact]
    public async Task Bulk_release_returns_cases_to_pool_and_skips_others_with_reason()
    {
        var (db, apps) = await Seed();
        using var _ = db;
        var ids = new[] { "locked", "moved", "leave", "ready", "done", "active", "pool" }.Select(x => apps[x].Id).Append(Guid.NewGuid()).ToArray();
        var result = await Service(db).ReleaseStranded(Manager, new(ids, "Cán bộ đã nghỉ việc"), "token", default);

        Assert.Null(result.Error);
        Assert.Equal(3, result.Value!.Released);
        var item = result.Value.Items.ToDictionary(x => x.ApplicationId);
        Assert.Equal(ApplicationStates.Submitted, apps["locked"].Status); // UNDER_REVIEW → hàng chờ
        Assert.Null(apps["locked"].AssignedOfficerId);
        Assert.Equal(4, item[apps["locked"].Id].AssignmentVersion);
        Assert.Equal(ApplicationStates.Submitted, apps["moved"].Status);
        Assert.Null(apps["moved"].AssignedOfficerId);
        Assert.Equal(ApplicationStates.NeedRevision, apps["leave"].Status); // giữ trạng thái chờ bổ sung
        Assert.Null(apps["leave"].AssignedOfficerId);
        Assert.Equal("USE_TRANSFER", item[apps["ready"].Id].Skipped);
        Assert.Equal(Locked, apps["ready"].AssignedOfficerId);
        Assert.Equal("INVALID_STATUS", item[apps["done"].Id].Skipped);
        Assert.Equal("OFFICER_AVAILABLE", item[apps["active"].Id].Skipped);
        Assert.Equal(Active, apps["active"].AssignedOfficerId);
        Assert.Equal("NOT_ASSIGNED", item[apps["pool"].Id].Skipped);
        Assert.Equal("NOT_FOUND", item[ids[^1]].Skipped);
        Assert.Equal(3, await db.AssignmentHistory.CountAsync(x => x.Action == "RELEASE" && x.ActorId == Manager.Id));
        Assert.Equal(1, await db.StatusHistory.CountAsync(x => x.ToStatus == ApplicationStates.Submitted && x.FromStatus == ApplicationStates.UnderReview));
    }

    [Fact]
    public async Task Bulk_release_validates_input()
    {
        using var db = CreateDb();
        Assert.Equal("dispatch.invalid_input", (await Service(db).ReleaseStranded(Manager, new([], "Lý do hợp lệ"), "t", default)).Error?.Code);
        Assert.Equal("dispatch.invalid_input", (await Service(db).ReleaseStranded(Manager, new([Guid.NewGuid()], "abc"), "t", default)).Error?.Code);
        var many = Enumerable.Range(0, DispatchService.MaxStrandedRelease + 1).Select(_ => Guid.NewGuid()).ToArray();
        Assert.Equal("dispatch.invalid_input", (await Service(db).ReleaseStranded(Manager, new(many, "Lý do hợp lệ"), "t", default)).Error?.Code);
    }

    private static ResubmitApplicationCommand Resubmit(ApplicationRecord a) =>
        new(Citizen, a.Id, new ResubmitInput(1, System.Text.Json.JsonDocument.Parse("{}").RootElement, []), "Nguyễn Văn A");

    [Fact]
    public async Task Resubmit_releases_officer_on_approved_leave_to_pool()
    {
        var a = App(ApplicationStates.NeedRevision, OnLeave, "HS-9");
        var guard = new FakeShiftGuard { OnLeave = OnLeave };
        var result = await new ReviewHandlers(new Store(a), TimeProvider.System, guard).Handle(Resubmit(a), default);

        Assert.Null(result.Error);
        Assert.Equal(ApplicationStates.Submitted, a.Status);
        Assert.Null(a.AssignedOfficerId);
        var release = Assert.Single(a.AssignmentHistory);
        Assert.Equal(("RELEASE", Guid.Empty, OnLeave), (release.Action, release.ActorId, release.FromOfficerId!.Value));
        Assert.Equal(ReviewHandlers.ResubmitReleaseReason, release.Reason);
        Assert.True(WorkflowOutboxCapture.ResubmittedToPool(a.History.Last(), a));
    }

    [Fact]
    public async Task Resubmit_keeps_available_officer_or_different_officer()
    {
        var a = App(ApplicationStates.NeedRevision, Active, "HS-10");
        Assert.Null((await new ReviewHandlers(new Store(a), TimeProvider.System, FakeShiftGuard.OnShift).Handle(Resubmit(a), default)).Error);
        Assert.Equal(Active, a.AssignedOfficerId);
        Assert.Empty(a.AssignmentHistory);
        Assert.False(WorkflowOutboxCapture.ResubmittedToPool(a.History.Last(), a));

        // Hồ sơ đã được chuyển cho người khác giữa lúc kiểm tra và lúc khóa → không gỡ nhầm.
        var b = App(ApplicationStates.NeedRevision, Active, "HS-11");
        Assert.Null((await new ReviewHandlers(new Store(b), TimeProvider.System, new FakeShiftGuard { OnLeave = OnLeave }).Handle(Resubmit(b), default)).Error);
        Assert.Equal(Active, b.AssignedOfficerId);
    }
}
