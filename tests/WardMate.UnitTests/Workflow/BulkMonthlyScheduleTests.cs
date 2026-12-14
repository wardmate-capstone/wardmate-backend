using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

public sealed class BulkMonthlyScheduleTests
{
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid OfficerAId = Guid.NewGuid();
    private static readonly Guid OfficerBId = Guid.NewGuid();
    private static readonly Guid InactiveId = Guid.NewGuid();
    private static readonly Guid OtherWardId = Guid.NewGuid();

    private static readonly ReviewActor Manager = new(ManagerId, IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Lãnh đạo W01");
    private static readonly ReviewActor OfficerActor = new(OfficerAId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ A");

    private sealed class FakeDirectory(params DispatchOfficer[] officers) : IDispatchDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult(officers);
    }

    private static DispatchOfficer Eligible(Guid id, string name, string ward = "W01") =>
        new(id, name, IsActive: true, ward, ["FRONT_DESK_OFFICER"], [1], ["workflow.staffing.read"]);

    private static WorkflowDbContext CreateDb() => new(
        new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase("BulkSchedule_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static DateTimeOffset Vn(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(7));

    private static BulkShiftWindow[] StandardShifts =>
    [
        new(new TimeOnly(7, 30), new TimeOnly(11, 30)),
        new(new TimeOnly(13, 0), new TimeOnly(17, 0))
    ];

    private static string Fingerprint(IEnumerable<ScheduleSlot> slots) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(slots.OrderBy(s => s.ShiftId)
            .Select(s => new { s.ShiftId, s.OfficerId, Start = s.StartsAt.UtcTicks, End = s.EndsAt.UtcTicks, s.ShiftVersion }))));

    [Fact]
    public async Task BulkAssign_Preview_defaults_to_all_eligible_ward_officers_without_saving_draft()
    {
        using var db = CreateDb();
        db.CalendarClosures.Add(new CalendarClosure
        {
            ClosureDate = new DateOnly(2026, 12, 25),
            Reason = "Nghỉ lễ thử nghiệm",
            CreatedBy = ManagerId
        });
        await db.SaveChangesAsync();

        var directory = new FakeDirectory(
            Eligible(OfficerAId, "Nguyen Van A"),
            Eligible(OfficerBId, "Tran Thi B"),
            new DispatchOfficer(InactiveId, "Nghi viec", IsActive: false, "W01", ["FRONT_DESK_OFFICER"], [1]),
            Eligible(OtherWardId, "Phuong khac", "W02"),
            new DispatchOfficer(ManagerId, "Manager", IsActive: true, "W01", ["MANAGER", "FRONT_DESK_OFFICER"], [1]));

        // 2026-11-30 -> all 23 weekdays in 12/2026 are in future, minus 1 closure (2026-12-25) = 22 days/officer
        var clock = new MutableTime(Vn(2026, 11, 30, 8, 0));
        var service = new MonthlyScheduleService(db, clock, directory);

        var result = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, StandardShifts),
            "tok",
            default);

        Assert.Null(result.Error);
        var view = Assert.IsType<BulkScheduleResult>(result.Value);
        Assert.Equal(new DateOnly(2026, 12, 1), view.Month);
        Assert.Equal(44, view.TotalAddedDays);
        Assert.Equal(88, view.TotalAddedShifts);
        Assert.Equal(2, view.OfficerSummaries.Length);
        Assert.All(view.OfficerSummaries, s =>
        {
            Assert.Equal(22, s.AddedDays);
            Assert.Equal(44, s.AddedShifts);
            Assert.Equal(0, s.SkippedDays);
        });
        Assert.Null(view.Draft);
        Assert.False(await db.ScheduleRevisions.AnyAsync());
    }

    [Fact]
    public async Task BulkAssign_Selected_officers_preserves_existing_draft_and_official_slots_on_save()
    {
        using var db = CreateDb();
        var officialShift = new OfficerShift
        {
            Id = Guid.NewGuid(),
            OfficerId = OfficerBId,
            WardCode = "W01",
            Version = 1,
            StartsAtUtc = Vn(2026, 12, 1, 7, 30).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 1, 16, 30).UtcDateTime
        };
        db.Shifts.Add(officialShift);

        var officialSlots = new[]
        {
            new ScheduleSlot(officialShift.Id, OfficerBId, new(officialShift.StartsAtUtc), new(officialShift.EndsAtUtc), 1)
        };
        var extraDraftSlot = new ScheduleSlot(Guid.NewGuid(), OfficerAId, Vn(2026, 12, 2, 8, 0), Vn(2026, 12, 2, 16, 0));
        var existingDraftSlots = new[] { officialSlots[0], extraDraftSlot };
        db.ScheduleRevisions.Add(new ScheduleRevision
        {
            WardCode = "W01",
            Month = new DateOnly(2026, 12, 1),
            Version = 1,
            Status = "DRAFT",
            BaseFingerprint = Fingerprint(officialSlots),
            SlotsJson = JsonSerializer.Serialize(existingDraftSlots),
            ActorId = ManagerId,
            Reason = "Draft cũ"
        });
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 11, 30, 8, 0));
        var service = new MonthlyScheduleService(
            db,
            clock,
            new FakeDirectory(Eligible(OfficerAId, "Cán bộ A"), Eligible(OfficerBId, "Cán bộ B")));

        var result = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(
                Year: 2026,
                Month: 12,
                Shifts: StandardShifts,
                ApplyToAllOfficers: false,
                OfficerIds: [OfficerAId],
                SaveDraft: true,
                ExpectedVersion: 1,
                BaseFingerprint: Fingerprint(officialSlots)),
            "tok",
            default);

        Assert.Null(result.Error);
        var view = Assert.IsType<BulkScheduleResult>(result.Value);
        Assert.Single(view.OfficerSummaries);
        // 23 weekdays minus 2026-12-02 already in existing DRAFT = 22 added days
        Assert.Equal(22, view.OfficerSummaries[0].AddedDays);
        Assert.Equal(44, view.OfficerSummaries[0].AddedShifts);
        Assert.Equal(1, view.OfficerSummaries[0].SkippedDays);

        Assert.NotNull(view.Draft);
        Assert.Equal(2, view.Draft!.Version);
        Assert.Equal("DRAFT", view.Draft.Status);
        // Kept official (OfficerB) + existing draft slot (OfficerA on 12-02) + 44 new slots = 46
        Assert.Equal(46, view.Draft.Slots.Length);
        Assert.Contains(view.Draft.Slots, s => s.ShiftId == officialShift.Id);
        Assert.Contains(view.Draft.Slots, s => s.ShiftId == extraDraftSlot.ShiftId);
    }

    [Fact]
    public async Task BulkAssign_Validation_errors_and_ward_scope()
    {
        using var db = CreateDb();
        var clock = new MutableTime(Vn(2026, 11, 30, 8, 0));
        var service = new MonthlyScheduleService(
            db,
            clock,
            new FakeDirectory(Eligible(OfficerAId, "Cán bộ A"), Eligible(OtherWardId, "Khác phường", "W02")));

        var forbidden = await service.BulkAssign(OfficerActor, new BulkScheduleInput(2026, 12, StandardShifts), "tok", default);
        Assert.Equal(403, forbidden.Error?.Status);

        var under8h = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, [new(new(8, 0), new(11, 30)), new(new(13, 0), new(16, 30))]),
            "tok",
            default);
        Assert.Equal(400, under8h.Error?.Status);
        Assert.Equal("schedule.daily_hours_insufficient", under8h.Error?.Code);

        var overlapping = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, [new(new(7, 30), new(12, 0)), new(new(11, 30), new(16, 30))]),
            "tok",
            default);
        Assert.Equal(400, overlapping.Error?.Status);
        Assert.Equal("schedule.shift_overlap", overlapping.Error?.Code);

        var emptyManual = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, StandardShifts, ApplyToAllOfficers: false, OfficerIds: []),
            "tok",
            default);
        Assert.Equal(400, emptyManual.Error?.Status);
        Assert.Equal("schedule.no_officers_selected", emptyManual.Error?.Code);

        var wrongWardOfficer = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, StandardShifts, ApplyToAllOfficers: false, OfficerIds: [OtherWardId]),
            "tok",
            default);
        Assert.Equal(422, wrongWardOfficer.Error?.Status);
        Assert.Equal("schedule.officer_ineligible", wrongWardOfficer.Error?.Code);
    }

    [Fact]
    public async Task BulkAssign_Skips_leaves_and_weekly_48h_cap_and_blocks_saving_empty_draft()
    {
        using var db = CreateDb();
        // OfficerA has approved leave covering Mon–Fri of a single custom 1-day test or full month leave -> test zero added days
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerAId,
            WardCode = "W01",
            StartsAtUtc = Vn(2026, 12, 1, 0, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 31, 23, 59).UtcDateTime,
            Reason = "Nghỉ cả tháng",
            Status = "APPROVED"
        });
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 11, 30, 8, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(Eligible(OfficerAId, "Cán bộ A")));

        // Preview succeeds with 0 added days and exact message shown in UI
        var preview = await service.BulkAssign(Manager, new BulkScheduleInput(2026, 12, StandardShifts), "tok", default);
        Assert.Null(preview.Error);
        var previewView = Assert.IsType<BulkScheduleResult>(preview.Value);
        Assert.Equal(0, previewView.TotalAddedShifts);
        Assert.Equal("Không thêm: đã có lịch hoặc nghỉ", previewView.OfficerSummaries[0].StatusText);

        // Saving draft when 0 shifts added fails cleanly with 409
        var saveEmpty = await service.BulkAssign(Manager, new BulkScheduleInput(2026, 12, StandardShifts, SaveDraft: true), "tok", default);
        Assert.Equal(409, saveEmpty.Error?.Status);
        Assert.Equal("schedule.no_slots_added", saveEmpty.Error?.Code);

        // Weekly 48h cap: 5h + 5h = 10h/day -> max 4 days/week (40h <= 48h), 5th weekday would be 50h -> skipped cleanly
        var serviceB = new MonthlyScheduleService(db, clock, new FakeDirectory(Eligible(OfficerBId, "Cán bộ B")));
        var tenHourShifts = new BulkShiftWindow[]
        {
            new(new TimeOnly(7, 0), new TimeOnly(12, 0)),
            new(new TimeOnly(13, 0), new TimeOnly(18, 0))
        };
        var weeklyCapRes = await serviceB.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, tenHourShifts, ApplyToAllOfficers: false, OfficerIds: [OfficerBId], SaveDraft: true),
            "tok",
            default);
        Assert.Null(weeklyCapRes.Error);
        var weeklyCapView = Assert.IsType<BulkScheduleResult>(weeklyCapRes.Value);
        // Dec 2026 weeks: W1 (1..4)=4d(<=4), W2 (7..11)=5->4d, W3 (14..18)=5->4d, W4 (21..25)=5->4d, W5 (28..31)=4d => 20 added days, 3 skipped days
        Assert.Equal(20, weeklyCapView.TotalAddedDays);
        Assert.Equal(40, weeklyCapView.TotalAddedShifts);
        Assert.Equal(3, weeklyCapView.OfficerSummaries[0].SkippedDays);
    }

    [Fact]
    public async Task BulkAssign_Supports_over_500_monthly_slots_within_2000_limit_and_detects_version_conflict()
    {
        using var db = CreateDb();
        var officers = Enumerable.Range(1, 14)
            .Select(i => Eligible(Guid.NewGuid(), $"Cán bộ {i:D2}"))
            .ToArray();

        var clock = new MutableTime(Vn(2026, 11, 30, 8, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(officers));

        // 14 officers * 23 weekdays * 2 shifts = 644 shifts (> 500 old cap, <= 2000 new cap)
        var saved = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, StandardShifts, SaveDraft: true),
            "tok",
            default);

        Assert.Null(saved.Error);
        var view = Assert.IsType<BulkScheduleResult>(saved.Value);
        Assert.Equal(644, view.TotalAddedShifts);
        Assert.NotNull(view.Draft);
        Assert.Equal(644, view.Draft!.Slots.Length);

        // Sending stale ExpectedVersion=0 now returns 409 schedule.changed
        var conflict = await service.BulkAssign(
            Manager,
            new BulkScheduleInput(2026, 12, StandardShifts, SaveDraft: true, ExpectedVersion: 0),
            "tok",
            default);
        Assert.Equal(409, conflict.Error?.Status);
        Assert.Equal("schedule.changed", conflict.Error?.Code);
    }
}
