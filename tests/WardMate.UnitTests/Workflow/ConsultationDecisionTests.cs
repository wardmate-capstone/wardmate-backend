using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;

namespace WardMate.UnitTests.Workflow;

public sealed class ConsultationDecisionTests
{
    [Theory]
    [InlineData("PENDING_DISPATCH", "DECLINE_REQUEST", true)]
    [InlineData("PENDING_DISPATCH", "TRANSFER_TO_SPECIALIST", false)]
    [InlineData("OPEN", "TRANSFER_TO_SPECIALIST", false)]
    [InlineData("ANSWERED", "TRANSFER_TO_SPECIALIST", true)]
    [InlineData("ANSWERED", "KEEP_ASSIGNEE", true)]
    [InlineData("CLOSED", "KEEP_ASSIGNEE", false)]
    [InlineData("OPEN", null, true)]
    public void Manager_decision_depends_on_consultation_state(string status, string? decision, bool allowed)
        => Assert.Equal(allowed, new ApplicationConsultation { Status = status }.AllowsDecision(decision));

    private static readonly Guid CitizenId = Guid.NewGuid();
    private static readonly Guid AssigneeId = Guid.NewGuid();
    private static readonly Guid SpecialistId = Guid.NewGuid();
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid ProcedureId = Guid.NewGuid();
    private const string WardCode = "WARD_01";
    private const int CategoryId = 10;

    private static WorkflowDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase($"consultations_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new WorkflowDbContext(options);
    }

    private static ApplicationRecord SeedUnderReviewApplication(WorkflowDbContext db, DateTime now)
    {
        var app = new ApplicationRecord
        {
            Id = Guid.NewGuid(),
            ApplicationCode = "HS-TEST-001",
            UserId = CitizenId,
            ProcedureId = ProcedureId,
            ProcedureTitle = "Đăng ký khai sinh",
            CategoryId = CategoryId,
            WardCode = WardCode,
            Status = ApplicationStates.UnderReview,
            AssignedOfficerId = AssigneeId,
            AssignmentVersion = 1,
            FormData = "{}"
        };
        db.Applications.Add(app);
        db.Versions.Add(new ApplicationVersion
        {
            Id = Guid.NewGuid(),
            ApplicationId = app.Id,
            VersionNumber = 1,
            SnapshotData = "{}"
        });
        db.Shifts.Add(new OfficerShift
        {
            Id = Guid.NewGuid(),
            OfficerId = SpecialistId,
            WardCode = WardCode,
            StartsAtUtc = now.AddHours(-1),
            EndsAtUtc = now.AddHours(3)
        });
        db.SaveChanges();
        return app;
    }

    private static ConsultationService CreateService(WorkflowDbContext db, DateTime now)
    {
        var officers = new[]
        {
            new DispatchOfficer(
                SpecialistId,
                "Chuyên viên B",
                true,
                WardCode,
                ["FRONT_DESK_OFFICER"],
                [CategoryId],
                ["workflow.consultation.respond"])
        };
        return new ConsultationService(
            db,
            new FakeDispatchDirectory(officers),
            new FakeCatalogClient(),
            new FixedTimeProvider(now),
            Options.Create(new StaffingOptions { SkipShiftCheck = false }));
    }

    [Fact]
    public async Task Manager_can_create_multiple_open_consultations_for_same_specialist()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        await using var db = CreateInMemoryDb();
        var app = SeedUnderReviewApplication(db, now);
        var service = CreateService(db, now);
        var manager = new ReviewActor(ManagerId, false, WardCode, IsManager: true, FullName: "Quản lý");

        var first = await service.Create(manager, app.Id, new ConsultationInput(SpecialistId, 1, "Câu hỏi lần 1"), "token", default);
        var second = await service.Create(manager, app.Id, new ConsultationInput(SpecialistId, 1, "Câu hỏi lần 2"), "token", default);

        Assert.Null(first.Error);
        Assert.Null(second.Error);
        Assert.NotEqual(first.Value!.Id, second.Value!.Id);
        Assert.Equal("OPEN", first.Value.Status);
        Assert.Equal("OPEN", second.Value.Status);
        Assert.Equal(2, await db.Consultations.CountAsync(c => c.ApplicationId == app.Id && c.SpecialistId == SpecialistId));
    }

    [Fact]
    public async Task Officer_and_manager_can_dispatch_multiple_consultations_to_same_specialist_even_while_previous_is_open_or_answered()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        await using var db = CreateInMemoryDb();
        var app = SeedUnderReviewApplication(db, now);
        var service = CreateService(db, now);

        var assignee = new ReviewActor(AssigneeId, true, WardCode, FullName: "Cán bộ A");
        var manager = new ReviewActor(ManagerId, false, WardCode, IsManager: true, FullName: "Quản lý");
        var specialist = new ReviewActor(SpecialistId, true, WardCode, AssignedCategories: [CategoryId], FullName: "Chuyên viên B");

        // Lượt 1: A hỏi -> Manager giao B -> B trả lời (ANSWERED, chưa đóng)
        var req1 = await service.Request(assignee, app.Id, new ConsultationRequest(1, "Tham vấn đợt 1"), default);
        Assert.Null(req1.Error);
        var disp1 = await service.Dispatch(manager, app.Id, req1.Value!.Id, new ConsultationDispatch(0, SpecialistId), "token", default);
        Assert.Null(disp1.Error);
        var ans1 = await service.Reply(specialist, app.Id, disp1.Value!.Id, new ConsultationReply(1, "Ý kiến đợt 1", WillingToTakeOver: false), close: false, default);
        Assert.Null(ans1.Error);
        Assert.Equal("ANSWERED", ans1.Value!.Status);

        // Lượt 2: A hỏi tiếp -> Manager vẫn giao tiếp cho chính B được dù phiếu đợt 1 chưa CLOSED
        var req2 = await service.Request(assignee, app.Id, new ConsultationRequest(1, "Tham vấn đợt 2"), default);
        Assert.Null(req2.Error);
        var disp2 = await service.Dispatch(manager, app.Id, req2.Value!.Id, new ConsultationDispatch(0, SpecialistId), "token", default);
        Assert.Null(disp2.Error);
        Assert.Equal("OPEN", disp2.Value!.Status);

        // Lượt 3: Lần 2 đang OPEN chưa đóng, Manager vẫn tạo thêm phiếu thứ 3 cho B được
        var direct3 = await service.Create(manager, app.Id, new ConsultationInput(SpecialistId, 1, "Tham vấn bổ sung đợt 3"), "token", default);
        Assert.Null(direct3.Error);
        Assert.Equal(3, await db.Consultations.CountAsync(c => c.ApplicationId == app.Id && c.SpecialistId == SpecialistId && c.Status != "CLOSED"));

        // Chuyên viên vẫn xem được tài liệu và trả lời phiếu 2 độc lập
        var docAccess = await service.DocumentAccess(specialist, app.Id, default);
        Assert.Null(docAccess.Error);
        var ans2 = await service.Reply(specialist, app.Id, disp2.Value.Id, new ConsultationReply(1, "Ý kiến đợt 2", WillingToTakeOver: true), close: false, default);
        Assert.Null(ans2.Error);
        Assert.Equal("ANSWERED", ans2.Value!.Status);
    }

    private sealed class FakeDispatchDirectory(DispatchOfficer[] officers) : IDispatchDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult(officers);
    }

    private sealed class FakeCatalogClient : IProcedureCatalogClient
    {
        public Task<WorkflowResult<ProcedureSnapshot>> Get(Guid procedureId, CancellationToken ct) =>
            Task.FromResult(WorkflowResult<ProcedureSnapshot>.Ok(
                new ProcedureSnapshot(procedureId, "Đăng ký khai sinh", true, null, null, null, CategoryId, "Hộ tịch")));
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }
}
