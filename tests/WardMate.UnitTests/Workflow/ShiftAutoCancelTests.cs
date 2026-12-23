using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

// WF-WS-15 (ngày đóng cửa hủy/khôi phục ca, tạo ca lẻ chặn ngày đóng cửa), WF-WS-16 (duyệt nghỉ hủy ca), WF-WS-17 (không cần xác nhận lịch).
public sealed class ShiftAutoCancelTests
{
    private static readonly Guid OfficerId = Guid.NewGuid(), OtherWardOfficer = Guid.NewGuid();
    private static readonly ReviewActor Manager = new(Guid.NewGuid(), IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Lãnh đạo");
    private static readonly ReviewActor Officer = new(OfficerId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ A");
    private static readonly CalendarActor WardManager = new(Manager.Id, "W01", CanReadWard: true, CanManageWard: true, CanManageNational: false, FullName: "Lãnh đạo");
    private static readonly CalendarActor ItAdmin = new(Guid.NewGuid(), null, CanReadWard: false, CanManageWard: false, CanManageNational: true, FullName: "IT");

    private sealed class Directory : IWorkflowDirectory, IDispatchDirectory
    {
        public Task<WorkflowAccess?> Access(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> WardStatus(string code, CancellationToken ct) => Task.FromResult<string?>("ACTIVE");
        public Task<string?> WardName(string code, CancellationToken ct) => Task.FromResult<string?>("Phường 1");
        public Task<OfficerTarget?> Officer(Guid id, string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) =>
            Task.FromResult<DispatchOfficer[]>([new(OfficerId, "Cán bộ A", IsActive: true, "W01", ["FRONT_DESK_OFFICER"], [1], ["workflow.staffing.read"])]);
    }

    private static WorkflowDbContext CreateDb() => new(new DbContextOptionsBuilder<WorkflowDbContext>()
        .UseInMemoryDatabase("ShiftAutoCancel_" + Guid.NewGuid())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    private static DateTimeOffset Vn(int y, int m, int d, int h, int min = 0) => new(y, m, d, h, min, 0, TimeSpan.FromHours(7));

    private static OfficerShift Shift(Guid officer, string ward, DateTimeOffset start, double hours = 4) => new()
    { OfficerId = officer, WardCode = ward, Version = 1, StartsAtUtc = start.UtcDateTime, EndsAtUtc = start.AddHours(hours).UtcDateTime };

    [Fact]
    public async Task Ward_closure_cancels_that_days_shifts_and_cancelling_it_restores_them()
    {
        using var db = CreateDb();
        var morning = Shift(OfficerId, "W01", Vn(2026, 12, 24, 7, 30));
        var afternoon = Shift(OfficerId, "W01", Vn(2026, 12, 24, 13, 0));
        var nextDay = Shift(OfficerId, "W01", Vn(2026, 12, 25, 7, 30));
        var otherWard = Shift(OtherWardOfficer, "W02", Vn(2026, 12, 24, 7, 30));
        db.Shifts.AddRange(morning, afternoon, nextDay, otherWard);
        await db.SaveChangesAsync();
        var clock = new MutableTime(Vn(2026, 12, 20, 9, 0));
        var service = new CalendarClosureService(db, new Directory(), clock);

        var created = await service.Create(WardManager, new(new DateOnly(2026, 12, 24), "Bầu cử"), national: false, default);

        Assert.Null(created.Error);
        Assert.Equal(2, created.Value!.CancelledShifts);
        Assert.NotNull(morning.CancelledAtUtc);
        Assert.Equal(created.Value.Closure.Id, morning.CancelledByClosureId);
        Assert.Contains("Bầu cử", morning.CancellationReason);
        Assert.Equal(2, morning.Version);
        Assert.NotNull(afternoon.CancelledAtUtc);
        Assert.Null(nextDay.CancelledAtUtc);
        Assert.Null(otherWard.CancelledAtUtc);
        Assert.Contains("NO_ACTIVE_SHIFT", await StaffingLocks.Availability(db, OfficerId, "W01", Vn(2026, 12, 24, 9, 0).UtcDateTime, default));

        var cancelled = await service.Cancel(WardManager, created.Value.Closure.Id, new("Hoãn bầu cử"), default);
        Assert.Null(cancelled.Error);
        Assert.Equal(2, cancelled.Value!.RestoredShifts);
        Assert.Null(morning.CancelledAtUtc);
        Assert.Null(morning.CancelledByClosureId);
        Assert.Equal(3, morning.Version);
    }

    [Fact]
    public async Task National_closure_cancels_shifts_in_every_ward_but_keeps_shift_already_started_today()
    {
        using var db = CreateDb();
        var started = Shift(OfficerId, "W01", Vn(2026, 12, 20, 7, 30));
        var later = Shift(OfficerId, "W01", Vn(2026, 12, 20, 13, 0));
        var otherWard = Shift(OtherWardOfficer, "W02", Vn(2026, 12, 20, 13, 0));
        db.Shifts.AddRange(started, later, otherWard);
        await db.SaveChangesAsync();
        var clock = new MutableTime(Vn(2026, 12, 20, 9, 0));

        var created = await new CalendarClosureService(db, new Directory(), clock).Create(ItAdmin, new(new DateOnly(2026, 12, 20), "Nghỉ đột xuất"), national: true, default);

        Assert.Null(created.Error);
        Assert.Equal(2, created.Value!.CancelledShifts);
        Assert.Null(started.CancelledAtUtc);
        Assert.NotNull(later.CancelledAtUtc);
        Assert.NotNull(otherWard.CancelledAtUtc);
    }

    [Fact]
    public async Task CreateShift_on_closure_day_needs_allowClosure()
    {
        using var db = CreateDb();
        db.CalendarClosures.Add(new CalendarClosure { ClosureDate = new DateOnly(2027, 1, 1), Reason = "Tết Dương lịch", EffectiveFromUtc = Vn(2027, 1, 1, 0, 0).UtcDateTime });
        await db.SaveChangesAsync();
        var service = new StaffingService(db, new Directory(), new MutableTime(Vn(2026, 12, 20, 9, 0)), new ConfigurationBuilder().Build());

        var blocked = await service.CreateShift(Manager, new(OfficerId, Vn(2027, 1, 1, 7, 30), Vn(2027, 1, 1, 11, 30)), "tok", default);
        Assert.Equal(409, blocked.Error?.Status);
        Assert.Equal("staffing.closure", blocked.Error?.Code);

        var allowed = await service.CreateShift(Manager, new(OfficerId, Vn(2027, 1, 1, 7, 30), Vn(2027, 1, 1, 11, 30), AllowClosure: true), "tok", default);
        Assert.Null(allowed.Error);
    }

    [Fact]
    public async Task Approving_leave_cancels_inside_shifts_keeps_partial_ones_counts_days_and_cancel_restores()
    {
        using var db = CreateDb();
        var day1Morning = Shift(OfficerId, "W01", Vn(2026, 12, 22, 7, 30));
        var day1Afternoon = Shift(OfficerId, "W01", Vn(2026, 12, 22, 13, 0));
        var day2Morning = Shift(OfficerId, "W01", Vn(2026, 12, 23, 7, 30));
        db.Shifts.AddRange(day1Morning, day1Afternoon, day2Morning);
        // Nghỉ cả ngày 22 và đến 09:00 ngày 23 (ca sáng 23 chỉ giao một phần).
        var leave = new OfficerLeave { OfficerId = OfficerId, WardCode = "W01", Reason = "Việc gia đình", Status = "PENDING",
            StartsAtUtc = Vn(2026, 12, 22, 0, 0).UtcDateTime, EndsAtUtc = Vn(2026, 12, 23, 9, 0).UtcDateTime };
        db.Leaves.Add(leave);
        await db.SaveChangesAsync();
        var clock = new MutableTime(Vn(2026, 12, 20, 9, 0));
        var service = new StaffingService(db, new Directory(), clock, new ConfigurationBuilder().Build());

        var approved = await service.DecideLeave(Manager, leave.Id, new(0, "APPROVED", "Đồng ý"), default);

        Assert.Null(approved.Error);
        Assert.Equal(leave.Id, day1Morning.CancelledByLeaveId);
        Assert.Equal(leave.Id, day1Afternoon.CancelledByLeaveId);
        Assert.Contains("Nghỉ đã duyệt", day1Morning.CancellationReason);
        Assert.Null(day2Morning.CancelledAtUtc);

        // Thống kê vẫn tính ngày 22 (2/2 ca) = 1 ngày và ngày 23 (1/1 ca giao) = 1 ngày, không về 0.
        var stats = await service.LeaveStatistics(Officer, 2026, 12, null, "tok", default);
        Assert.Null(stats.Error);
        Assert.Equal(2.0, stats.Value!.Totals.ApprovedDays);

        var cancelledLeave = await service.DecideLeave(Manager, leave.Id, new(1, "CANCELLED", "Cán bộ đi làm lại"), default);
        Assert.Null(cancelledLeave.Error);
        Assert.Null(day1Morning.CancelledAtUtc);
        Assert.Null(day1Afternoon.CancelledByLeaveId);
    }

    [Fact]
    public async Task Leave_draft_create_rejects_past_start()
    {
        using var db = CreateDb();
        db.Shifts.Add(Shift(OfficerId, "W01", Vn(2026, 12, 20, 7, 30)));
        await db.SaveChangesAsync();
        var drafts = new LeaveDraftService(db, new ConfigurationBuilder().Build(), new MutableTime(Vn(2026, 12, 20, 9, 0)), null);

        var past = await drafts.Create(Officer, new(Vn(2026, 12, 20, 7, 30), Vn(2026, 12, 20, 11, 30), "Nghỉ hồi tố", Guid.NewGuid()), Guid.NewGuid(), default);

        Assert.Equal(400, past.Error?.Status);
        Assert.Equal("leave.start_in_past", past.Error?.Code);
    }

    [Fact]
    public async Task Published_schedule_counts_as_confirmed_without_officer_action()
    {
        using var db = CreateDb();
        var shift = Shift(OfficerId, "W01", Vn(2026, 12, 22, 7, 30));
        shift.CreatedAtUtc = Vn(2026, 12, 1, 8, 0).UtcDateTime;
        db.Shifts.Add(shift);
        db.ScheduleRevisions.Add(new ScheduleRevision { WardCode = "W01", Month = new DateOnly(2026, 12, 1), Status = "PUBLISHED", PublishedAtUtc = Vn(2026, 12, 2, 8, 0).UtcDateTime });
        await db.SaveChangesAsync();
        var service = new MonthlyScheduleService(db, new MutableTime(Vn(2026, 12, 20, 9, 0)), new Directory());

        var result = await service.Month(Officer, new DateOnly(2026, 12, 1), default);

        var view = Assert.IsType<MonthlyView>(result.Value);
        Assert.False(view.ConfirmationRequired);
        var confirmation = Assert.Single(view.Confirmations);
        Assert.True(confirmation.AutoConfirmed);
        Assert.Equal(Vn(2026, 12, 2, 8, 0).UtcDateTime, confirmation.ConfirmedAtUtc);
    }
}
