using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WardMate.EventBus;
using WardMate.Services.AnalyticsSystem.Application;
using WardMate.Services.AnalyticsSystem.Domain;
using WardMate.Services.AnalyticsSystem.Infrastructure;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

public sealed class LeaveQuotaAndHolidayNoticeTests
{
    private static readonly Guid AdminId = Guid.NewGuid();
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid OfficerId = Guid.NewGuid();
    private static readonly CalendarActor ItAdmin = new(AdminId, null, false, false, true, "IT Admin");
    private static readonly CalendarActor CalManager = new(ManagerId, "W01", true, true, false, "Manager W01");
    private static readonly CalendarActor CalOfficer = new(OfficerId, "W01", true, false, false, "Officer W01");
    private static readonly ReviewActor Manager = new(ManagerId, IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Manager W01");
    private static readonly ReviewActor Officer = new(OfficerId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Officer W01");

    private sealed class FakeDirectory(params DispatchOfficer[] officers) : IDispatchDirectory, IWorkflowDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult(officers);
        public Task<WorkflowAccess?> Access(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> WardStatus(string code, CancellationToken ct) => Task.FromResult<string?>("ACTIVE");
        public Task<string?> WardName(string code, CancellationToken ct) => Task.FromResult<string?>("Phường W01");
        public Task<OfficerTarget?> Officer(Guid id, string token, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeRecipients(params RecipientContact[] contacts) : IRecipientContacts
    {
        public Task<RecipientContact[]> Find(Guid[] userIds, string? wardCode, CancellationToken ct, bool staffingManagers = false)
            => Task.FromResult(contacts.Where(c => userIds.Length == 0 || userIds.Contains(c.UserId)).ToArray());
    }

    private static DispatchOfficer Eligible(Guid id) =>
        new(id, "Officer W01", IsActive: true, "W01", ["FRONT_DESK_OFFICER"], [1], ["workflow.staffing.read"]);

    private static WorkflowDbContext CreateWorkflowDb() => new(
        new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase("QuotaHoliday_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static NotificationDbContext CreateNotifDb() => new(
        new DbContextOptionsBuilder<NotificationDbContext>()
            .UseInMemoryDatabase("HolidayNotif_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static DateTimeOffset Vn(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(7));

    [Fact]
    public async Task Daily_shift_limit_blocks_more_than_two_shifts_per_day_in_CreateShift_and_WeekPattern()
    {
        using var db = CreateWorkflowDb();
        var clock = new MutableTime(Vn(2026, 12, 10, 8, 0));
        var dir = new FakeDirectory(Eligible(OfficerId));
        var staffing = new StaffingService(db, dir, clock, new ConfigurationBuilder().Build());
        var schedules = new MonthlyScheduleService(db, clock, dir);

        var s1 = await staffing.CreateShift(Manager, new(OfficerId, Vn(2026, 12, 14, 9, 0), Vn(2026, 12, 14, 15, 0)), "tok", default);
        Assert.Null(s1.Error);

        // Shift 2 allowed (still <= 2)
        var s2 = await staffing.CreateShift(Manager, new(OfficerId, Vn(2026, 12, 14, 15, 0), Vn(2026, 12, 14, 17, 0)), "tok", default);
        Assert.Null(s2.Error);

        // Shift 3 on same day rejected -> daily_shift_limit_exceeded
        var s3 = await staffing.CreateShift(Manager, new(OfficerId, Vn(2026, 12, 14, 17, 0), Vn(2026, 12, 14, 19, 0)), "tok", default);
        Assert.NotNull(s3.Error);
        Assert.Equal(400, s3.Error.Status);
        Assert.Equal("staffing.daily_shift_limit_exceeded", s3.Error.Code);

        // Week pattern with 3 entries on same day also rejected
        var week = await schedules.Week(Manager, new(0, [
            new(DayOfWeek.Tuesday, new(7, 0), new(11, 0), OfficerId),
            new(DayOfWeek.Tuesday, new(11, 30), new(15, 30), OfficerId),
            new(DayOfWeek.Tuesday, new(16, 0), new(18, 0), OfficerId)
        ]), default);
        Assert.NotNull(week.Error);
        Assert.Equal(400, week.Error.Status);
        Assert.Equal("schedule.daily_shift_limit_exceeded", week.Error.Code);
    }

    [Fact]
    public async Task Leave_across_days_without_shift_only_counts_shift_days_against_quota()
    {
        using var db = CreateWorkflowDb();
        var clock = new MutableTime(Vn(2026, 12, 10, 8, 0));
        var quotas = new LeaveQuotaService(db, new FakeDirectory(Eligible(OfficerId)), clock);
        Assert.Null((await quotas.SetGlobal(ItAdmin, new(2026, 3.0, 3.0), default)).Error);
        // Chỉ có ca T5 17/12 và T2 21/12; T6 (lễ), T7, CN không có ca.
        foreach (var d in new[] { 17, 21 })
            db.Shifts.Add(new OfficerShift { OfficerId = OfficerId, WardCode = "W01", Version = 1, StartsAtUtc = Vn(2026, 12, d, 8, 0).UtcDateTime, EndsAtUtc = Vn(2026, 12, d, 17, 0).UtcDateTime });
        await db.SaveChangesAsync();

        var violation = await LeaveQuotaService.ValidateAgainstQuotaAsync(
            db, "W01", OfficerId, Vn(2026, 12, 17, 0, 0).UtcDateTime, Vn(2026, 12, 22, 0, 0).UtcDateTime, includePending: true);
        Assert.Null(violation);
    }

    [Fact]
    public async Task Quota_hierarchy_and_half_day_leave_calculation_enforced_from_submit_and_reflected_in_statistics()
    {
        using var db = CreateWorkflowDb();
        var clock = new MutableTime(Vn(2026, 12, 10, 8, 0));
        var dir = new FakeDirectory(Eligible(OfficerId));
        var quotas = new LeaveQuotaService(db, dir, clock);
        var staffing = new StaffingService(db, dir, clock, new ConfigurationBuilder().Build());
        var schedules = new MonthlyScheduleService(db, clock, dir);

        // Manager cannot set ward quota before IT Admin sets global cap
        var earlyWard = await quotas.SetWard(Manager, new(2026, 2, 10), default);
        Assert.NotNull(earlyWard.Error);
        Assert.Equal(409, earlyWard.Error.Status);

        // IT Admin sets global cap: 2 days/month, 12 days/year
        var globalRes = await quotas.SetGlobal(ItAdmin, new(2026, 2.0, 12.0), default);
        Assert.Null(globalRes.Error);

        // Manager cannot exceed Admin cap
        var overAdmin = await quotas.SetWard(Manager, new(2026, 3.0, 12.0), default);
        Assert.NotNull(overAdmin.Error);
        Assert.Equal(400, overAdmin.Error.Status);
        Assert.Equal("staffing.quota_exceeded_admin_limit", overAdmin.Error.Code);

        // Manager sets ward cap = 1.5 days/month, 10 days/year
        var wardRes = await quotas.SetWard(Manager, new(2026, 1.5, 10.0), default);
        Assert.Null(wardRes.Error);

        // Seed Dec 14: 2 shifts (4h + 4h) -> resting 1 shift = 0.5 day
        // Seed Dec 15: 1 shift (8h) -> resting 1 shift = 1.0 day
        // Seed Dec 16: 2 shifts (4h + 4h) -> resting 1 shift would make 0.5 + 1.0 + 0.5 = 2.0 > 1.5 -> blocked!
        var d14Shift1 = new OfficerShift { OfficerId = OfficerId, WardCode = "W01", Version = 1, StartsAtUtc = Vn(2026, 12, 14, 8, 0).UtcDateTime, EndsAtUtc = Vn(2026, 12, 14, 12, 0).UtcDateTime };
        var d14Shift2 = new OfficerShift { OfficerId = OfficerId, WardCode = "W01", Version = 1, StartsAtUtc = Vn(2026, 12, 14, 13, 0).UtcDateTime, EndsAtUtc = Vn(2026, 12, 14, 17, 0).UtcDateTime };
        var d15Shift1 = new OfficerShift { OfficerId = OfficerId, WardCode = "W01", Version = 1, StartsAtUtc = Vn(2026, 12, 15, 8, 0).UtcDateTime, EndsAtUtc = Vn(2026, 12, 15, 17, 0).UtcDateTime };
        var d16Shift1 = new OfficerShift { OfficerId = OfficerId, WardCode = "W01", Version = 1, StartsAtUtc = Vn(2026, 12, 16, 8, 0).UtcDateTime, EndsAtUtc = Vn(2026, 12, 16, 12, 0).UtcDateTime };
        var d16Shift2 = new OfficerShift { OfficerId = OfficerId, WardCode = "W01", Version = 1, StartsAtUtc = Vn(2026, 12, 16, 13, 0).UtcDateTime, EndsAtUtc = Vn(2026, 12, 16, 17, 0).UtcDateTime };
        db.Shifts.AddRange(d14Shift1, d14Shift2, d15Shift1, d16Shift1, d16Shift2);
        await db.SaveChangesAsync();

        // 1. Request half-day on Dec 14 via shift-change-requests (PENDING = 0.5)
        var req1 = await schedules.RequestChange(Officer, new(d14Shift1.Id, 1, "Nghỉ sáng 14/12"), default);
        Assert.Null(req1.Error);

        // 2. Request full-day on Dec 15 via POST /leaves (PENDING = 1.0 -> combined 1.5 <= 1.5)
        var req2 = await staffing.RequestLeave(Officer, new(Vn(2026, 12, 15, 8, 0), Vn(2026, 12, 15, 17, 0), "Nghỉ cả ngày 15/12"), default);
        Assert.Null(req2.Error);

        var myBalance = await quotas.GetMyQuota(Officer, 2026, 12, default);
        Assert.Null(myBalance.Error);
        Assert.Equal(1.5, myBalance.Value!.MonthlyPendingDays);
        Assert.Equal(0, myBalance.Value.MonthlyRemainingDays);

        // 3. Requesting another 0.5 day on Dec 16 must be blocked immediately on submit!
        var req3 = await schedules.RequestChange(Officer, new(d16Shift1.Id, 1, "Xin thêm 0.5 ngày"), default);
        Assert.NotNull(req3.Error);
        Assert.Equal(400, req3.Error.Status);
        Assert.Equal("schedule.quota_exceeded", req3.Error.Code);

        // 4. Approve req1 (d14Shift1 cancelled, Leave created = 0.5) & req2 (1.0)
        var scReq1 = Assert.IsType<ShiftChangeRequest>(req1.Value);
        var approve1 = await schedules.DecideChange(Manager, scReq1.Id, new("APPROVED", "Đồng ý"), "tok", default);
        Assert.Null(approve1.Error);
        var approve2 = await staffing.DecideLeave(Manager, req2.Value!.Id, new(0, "APPROVED", "Đồng ý"), default);
        Assert.Null(approve2.Error);

        // Statistics must count 0.5 (Dec 14 even after shift1 cancelled) + 1.0 (Dec 15) = 1.5 days
        var stats = await staffing.LeaveStatistics(Manager, 2026, 12, null, "tok", default);
        Assert.Null(stats.Error);
        Assert.Equal(1.5, stats.Value!.Totals.ApprovedDays);
    }

    [Fact]
    public async Task Holiday_today_notifies_both_manager_and_officer_once_per_day_and_delivers_to_analytics_inbox()
    {
        using var wdb = CreateWorkflowDb();
        using var ndb = CreateNotifDb();
        var clock = new MutableTime(Vn(2026, 12, 11, 9, 0));
        var closures = new CalendarClosureService(wdb, new FakeDirectory(), clock);

        // Add holiday for today (2026-12-11)
        var created = await closures.Create(ItAdmin, new(new(2026, 12, 11), "Ngày lễ toàn quốc test"), national: true, default);
        Assert.Null(created.Error);

        // Manager logs in -> returns holiday notice & queues 1 outbox event; second call same day does NOT queue duplicate
        var m1 = await closures.GetToday(CalManager, notifyInApp: true, default);
        Assert.Null(m1.Error);
        Assert.True(m1.Value!.IsHoliday);
        Assert.True(m1.Value.NotificationQueued);

        var m2 = await closures.GetToday(CalManager, notifyInApp: true, default);
        Assert.Null(m2.Error);
        Assert.True(m2.Value!.IsHoliday);
        Assert.False(m2.Value.NotificationQueued);

        // Officer logs in -> also gets holiday notice & queues 1 event for that officer
        var o1 = await closures.GetToday(CalOfficer, notifyInApp: true, default);
        Assert.Null(o1.Error);
        Assert.True(o1.Value!.IsHoliday);
        Assert.True(o1.Value.NotificationQueued);

        var outboxRows = await wdb.Outbox.OrderBy(x => x.CreatedAt).ToListAsync();
        Assert.Equal(2, outboxRows.Count);

        var managerContact = new RecipientContact(ManagerId, "m@ward.vn", "W01", IsOfficer: false, FullName: "Manager W01", IsStaffingManager: true, IsStaffingOfficer: false);
        var otherManagerSameWard = new RecipientContact(Guid.NewGuid(), "m2@ward.vn", "W01", IsOfficer: false, FullName: "Other Manager", IsStaffingManager: true, IsStaffingOfficer: false);
        var officerContact = new RecipientContact(OfficerId, "o@ward.vn", "W01", IsOfficer: true, FullName: "Officer W01", IsStaffingManager: false, IsStaffingOfficer: true);

        var mgrEvent = JsonSerializer.Deserialize<WorkflowEvent>(outboxRows[0].Payload)!;
        Assert.True(WorkflowNotificationConsumer.Valid(mgrEvent));
        Assert.True(NotificationInboxWorker.StaffingRecipient(mgrEvent, managerContact));
        Assert.False(NotificationInboxWorker.StaffingRecipient(mgrEvent, otherManagerSameWard));
        Assert.False(NotificationInboxWorker.StaffingRecipient(mgrEvent, officerContact));
        var mgrNotif = NotificationInboxWorker.CreateStaffing(mgrEvent, ManagerId);
        Assert.Equal("Thông báo ngày nghỉ lễ hôm nay", mgrNotif.Title);
        Assert.Equal("SYSTEM_ALERT", mgrNotif.Type);

        var offEvent = JsonSerializer.Deserialize<WorkflowEvent>(outboxRows[1].Payload)!;
        Assert.True(WorkflowNotificationConsumer.Valid(offEvent));
        Assert.True(NotificationInboxWorker.StaffingRecipient(offEvent, officerContact));
        Assert.False(NotificationInboxWorker.StaffingRecipient(offEvent, managerContact));
        var offNotif = NotificationInboxWorker.CreateStaffing(offEvent, OfficerId);
        Assert.Equal("Thông báo ngày nghỉ lễ hôm nay", offNotif.Title);
    }
}
