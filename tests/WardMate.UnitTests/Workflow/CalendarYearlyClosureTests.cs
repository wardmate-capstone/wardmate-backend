using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;

namespace WardMate.UnitTests.Workflow;

public sealed class CalendarYearlyClosureTests
{
    private sealed class FakeDirectory(string? wardName = "Phường 01") : IWorkflowDirectory
    {
        public Task<WorkflowAccess?> Access(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> WardStatus(string code, CancellationToken ct) => Task.FromResult<string?>("ACTIVE");
        public Task<string?> WardName(string code, CancellationToken ct) => Task.FromResult(wardName);
        public Task<OfficerTarget?> Officer(Guid id, string token, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
    }

    private static WorkflowDbContext CreateInMemoryDb() => new(
        new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase($"yearly_closures_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static readonly CalendarActor ItAdmin = new(Guid.NewGuid(), null, false, false, true, "Quản trị Hệ thống");
    private static readonly CalendarActor ManagerW01 = new(Guid.NewGuid(), "W01", true, true, false, "Trưởng phường W01");
    private static readonly CalendarActor ManagerW02 = new(Guid.NewGuid(), "W02", true, true, false, "Trưởng phường W02");
    private static readonly CalendarActor Citizen = new(Guid.NewGuid(), null, false, false, false, null, CanReadPublicNational: true);

    [Fact]
    public void VietnamHolidayCalendar_generates_solar_lunar_and_substitute_days_accurately()
    {
        var holidays2026 = VietnamHolidayCalendar.Generate(2026, includeSubstituteDays: true);
        var dates2026 = holidays2026.Select(x => x.Date).ToHashSet();

        // 01/01, Tet 2026 (17/02 is M1 -> 16/02..20/02), Gio To 26/04 (Sun -> sub 27/04), 30/04, 01/05, 02/09 & 03/09
        Assert.Contains(new DateOnly(2026, 1, 1), dates2026);
        Assert.Contains(new DateOnly(2026, 2, 16), dates2026);
        Assert.Contains(new DateOnly(2026, 2, 17), dates2026);
        Assert.Contains(new DateOnly(2026, 4, 26), dates2026);
        Assert.Contains(new DateOnly(2026, 4, 27), dates2026); // Substitute for Gio To on Sunday
        Assert.Contains(new DateOnly(2026, 4, 30), dates2026);
        Assert.Contains(new DateOnly(2026, 5, 1), dates2026);
        Assert.Contains(new DateOnly(2026, 9, 2), dates2026);
        Assert.Contains(new DateOnly(2026, 9, 3), dates2026);

        var holidays2027 = VietnamHolidayCalendar.Generate(2027, includeSubstituteDays: true);
        var dates2027 = holidays2027.Select(x => x.Date).ToHashSet();
        // Tet 2027 M1 = 2027-02-06 (Sat) -> statutory 05/02..09/02 + 2 substitute days (Sat 06 & Sun 07 -> Wed 10 & Thu 11)
        Assert.Contains(new DateOnly(2027, 2, 6), dates2027);
        Assert.Contains(new DateOnly(2027, 2, 10), dates2027);
        Assert.Contains(new DateOnly(2027, 2, 11), dates2027);
        // 01/05/2027 is Saturday -> substitute Monday 03/05/2027
        Assert.Contains(new DateOnly(2027, 5, 3), dates2027);
    }

    [Fact]
    public async Task SyncNationalYear_keeps_manual_admin_closures_adds_missing_is_idempotent_and_reschedules_once()
    {
        var now = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
        await using var db = CreateInMemoryDb();
        var service = new CalendarClosureService(db, new FakeDirectory(), new FixedClock(now));

        // Seed 1 manual national closure created earlier by IT_ADMIN on M2 Tet 2027 (2027-02-07)
        var manualDate = new DateOnly(2027, 2, 7);
        var manualCreate = await service.Create(ItAdmin, new ClosureInput(manualDate, "Nghỉ Tết theo thông báo thủ công"), national: true, default);
        Assert.Null(manualCreate.Error);

        // Seed an open KNOWN application whose deadline passes across 2027 Tet
        var policy = new ReviewDeadlinePolicy { Enabled = true, Applicable = true, WorkingMinutes = 10000 };
        var startUtc = new DateTime(2027, 1, 20, 3, 0, 0, DateTimeKind.Utc);
        var app = new ApplicationRecord
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            WardCode = "W01",
            ApplicationCode = "HS-2027-001",
            Status = "UNDER_REVIEW",
            SubmittedAt = startUtc,
            UpdatedAt = startUtc,
            DeadlineStatus = "KNOWN",
            DeadlinePolicySnapshot = JsonSerializer.Serialize(policy),
            DeadlineHistory = "[]",
            DueAtUtc = ReviewDeadline.AddWorkingTicks(startUtc, TimeSpan.FromMinutes(policy.WorkingMinutes).Ticks, policy, [])
        };
        var initialDue = app.DueAtUtc;
        db.Applications.Add(app);
        await db.SaveChangesAsync();

        var preview = await service.PreviewNationalYear(ItAdmin, 2027, includeSubstituteDays: true, nationalDayAdjacentBefore: false, default);
        Assert.Null(preview.Error);
        Assert.Equal(1, preview.Value!.ExistingCount);
        Assert.Equal(preview.Value.Items.Length - 1, preview.Value.NewCount);
        var existingPreviewItem = Assert.Single(preview.Value.Items, x => x.Date == manualDate);
        Assert.True(existingPreviewItem.AlreadyExists);
        Assert.Equal("Nghỉ Tết theo thông báo thủ công", existingPreviewItem.ExistingReason);

        var sync1 = await service.SyncNationalYear(ItAdmin, new NationalYearSyncInput(2027), default);
        Assert.Null(sync1.Error);
        Assert.Equal(1, sync1.Value!.SkippedExistingCount);
        Assert.Equal(0, sync1.Value.SkippedPastCount);
        Assert.Equal(preview.Value.NewCount, sync1.Value.AddedCount);
        Assert.Equal(1, sync1.Value.RescheduledApplications);
        Assert.True(app.DueAtUtc > initialDue);

        // Verify manual entry reason was preserved untouched
        var preserved = await db.CalendarClosures.SingleAsync(x => x.WardCode == null && x.ClosureDate == manualDate && x.CancelledAtUtc == null);
        Assert.Equal("Nghỉ Tết theo thông báo thủ công", preserved.Reason);

        // Running sync a second time must be idempotent
        var sync2 = await service.SyncNationalYear(ItAdmin, new NationalYearSyncInput(2027), default);
        Assert.Null(sync2.Error);
        Assert.Equal(0, sync2.Value!.AddedCount);
        Assert.Equal(preview.Value.Items.Length, sync2.Value.SkippedExistingCount);
        Assert.Equal(0, sync2.Value.RescheduledApplications);
    }

    [Fact]
    public async Task ListByYear_supports_citizen_ward_filtering_and_hides_cancelled_for_citizens()
    {
        var now = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
        await using var db = CreateInMemoryDb();
        var service = new CalendarClosureService(db, new FakeDirectory("Phường 01"), new FixedClock(now));

        await service.SyncNationalYear(ItAdmin, new NationalYearSyncInput(2027), default);
        var w01Active = await service.Create(ManagerW01, new ClosureInput(new DateOnly(2027, 6, 15), "Ngày bảo trì phường W01"), national: false, default);
        var w01Cancelled = await service.Create(ManagerW01, new ClosureInput(new DateOnly(2027, 6, 16), "Sẽ hủy"), national: false, default);
        await service.Cancel(ManagerW01, w01Cancelled.Value!.Closure.Id, new ClosureCancelInput("Mở lại bình thường"), default);
        await service.Create(ManagerW02, new ClosureInput(new DateOnly(2027, 7, 20), "Ngày nghỉ phường W02"), national: false, default);

        var citizenNational = await service.ListByYear(Citizen, 2027, wardCode: null, includeCancelled: true, default);
        Assert.Null(citizenNational.Error);
        Assert.Equal(citizenNational.Value!.NationalCount, citizenNational.Value.TotalActive);
        Assert.Equal(0, citizenNational.Value.WardCount);
        Assert.DoesNotContain(citizenNational.Value.Items, x => x.Cancelled);

        var citizenW01 = await service.ListByYear(Citizen, 2027, wardCode: "W01", includeCancelled: true, default);
        Assert.Null(citizenW01.Error);
        Assert.Equal(1, citizenW01.Value!.WardCount);
        Assert.Contains(citizenW01.Value.Items, x => x.Id == w01Active.Value!.Closure.Id);
        Assert.DoesNotContain(citizenW01.Value.Items, x => x.Id == w01Cancelled.Value!.Closure.Id);
        Assert.DoesNotContain(citizenW01.Value.Items, x => x.WardCode == "W02");

        var managerAll = await service.ListByYear(ManagerW01, 2027, wardCode: null, includeCancelled: true, default);
        Assert.Null(managerAll.Error);
        Assert.Contains(managerAll.Value!.Items, x => x.Id == w01Cancelled.Value!.Closure.Id && x.Cancelled);
    }

    [Fact]
    public async Task NonAdmin_cannot_preview_or_sync_national_year()
    {
        var now = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
        await using var db = CreateInMemoryDb();
        var service = new CalendarClosureService(db, new FakeDirectory(), new FixedClock(now));

        var previewManager = await service.PreviewNationalYear(ManagerW01, 2027, true, false, default);
        Assert.NotNull(previewManager.Error);
        Assert.Equal(403, previewManager.Error.Status);

        var syncCitizen = await service.SyncNationalYear(Citizen, new NationalYearSyncInput(2027), default);
        Assert.NotNull(syncCitizen.Error);
        Assert.Equal(403, syncCitizen.Error.Status);
    }
}
