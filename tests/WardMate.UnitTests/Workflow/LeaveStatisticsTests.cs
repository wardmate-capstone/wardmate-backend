using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

public sealed class LeaveStatisticsTests
{
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid OfficerAId = Guid.NewGuid();
    private static readonly Guid OfficerBId = Guid.NewGuid();
    private static readonly ReviewActor Manager = new(ManagerId, IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Lãnh đạo");
    private static readonly ReviewActor OfficerA = new(OfficerAId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Nguyễn Văn A");

    private sealed class FakeDirectory(params DispatchOfficer[] officers) : IDispatchDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult(officers);
    }

    private static DispatchOfficer WardOfficer(Guid id, string name, string ward = "W01") =>
        new(id, name, IsActive: true, ward, ["FRONT_DESK_OFFICER"], [1], ["workflow.staffing.read"]);

    private static WorkflowDbContext CreateDb() => new(
        new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase("LeaveStats_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static DateTime VnUtc(int year, int month, int day, int hour, int minute = 0) =>
        new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(7)).UtcDateTime;

    private static void AddShift(WorkflowDbContext db, Guid officerId, int year, int month, int day, int startHour = 8, int endHour = 17) =>
        db.Shifts.Add(new OfficerShift
        {
            OfficerId = officerId, WardCode = "W01",
            StartsAtUtc = VnUtc(year, month, day, startHour), EndsAtUtc = VnUtc(year, month, day, endHour)
        });

    private static LeaveStatisticsCalculator.ShiftSlice Slice(Guid officerId, int year, int month, int day, int startHour, int endHour) =>
        new(officerId, VnUtc(year, month, day, startHour), VnUtc(year, month, day, endHour));

    [Fact]
    public void Days_without_shift_inside_leave_range_count_zero()
    {
        // FE 17/12: nghỉ T5 17/12 → T2 21/12/2026, chỉ có ca T5 và T2 → 2 ngày, không phải 5.
        var leave = new LeaveStatisticsCalculator.LeaveSlice(OfficerAId, VnUtc(2026, 12, 17, 0), VnUtc(2026, 12, 22, 0));
        var shifts = new[] { Slice(OfficerAId, 2026, 12, 17, 8, 17), Slice(OfficerAId, 2026, 12, 21, 8, 17) };
        var start = VnUtc(2026, 12, 1, 0);
        var end = VnUtc(2027, 1, 1, 0);

        Assert.Equal(2, LeaveStatisticsCalculator.ComputeLeaveDays(start, end, [leave], shifts));
        Assert.Equal(0, LeaveStatisticsCalculator.ComputeLeaveDays(start, end, [leave], []));
    }

    [Fact]
    public void Single_and_double_shift_day_weights_unchanged()
    {
        var day = new DateOnly(2026, 12, 17);
        var one = new[] { Slice(OfficerAId, 2026, 12, 17, 8, 17) };
        var two = new[] { Slice(OfficerAId, 2026, 12, 17, 7, 12), Slice(OfficerAId, 2026, 12, 17, 13, 17) };
        var morning = new[] { (VnUtc(2026, 12, 17, 7), VnUtc(2026, 12, 17, 12)) };
        var fullDay = new[] { (VnUtc(2026, 12, 17, 0), VnUtc(2026, 12, 18, 0)) };

        Assert.Equal(1, LeaveStatisticsCalculator.CalculateDayLeaveWeight(day, one, fullDay));
        Assert.Equal(0.5, LeaveStatisticsCalculator.CalculateDayLeaveWeight(day, two, morning));
        Assert.Equal(1, LeaveStatisticsCalculator.CalculateDayLeaveWeight(day, two, fullDay));
    }

    [Fact]
    public async Task Approved_leave_still_counts_shifts_cancelled_by_that_leave()
    {
        using var db = CreateDb();
        var leave = new OfficerLeave
        {
            OfficerId = OfficerAId, WardCode = "W01", Status = "APPROVED",
            StartsAtUtc = VnUtc(2026, 12, 17, 0), EndsAtUtc = VnUtc(2026, 12, 22, 0), Reason = "Nghỉ qua lễ"
        };
        db.Leaves.Add(leave);
        foreach (var d in new[] { 17, 21 })
            db.Shifts.Add(new OfficerShift
            {
                OfficerId = OfficerAId, WardCode = "W01",
                StartsAtUtc = VnUtc(2026, 12, d, 8), EndsAtUtc = VnUtc(2026, 12, d, 17),
                CancelledAtUtc = VnUtc(2026, 12, 10, 9), CancelledByLeaveId = leave.Id
            });
        await db.SaveChangesAsync();

        var service = new StaffingService(
            db,
            new FakeDirectory(WardOfficer(OfficerAId, "Nguyễn Văn A")),
            new MutableTime(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(7))),
            new ConfigurationBuilder().Build());

        var res = await service.LeaveStatistics(Manager, 2026, 12, null, "tok", default);
        Assert.Null(res.Error);
        Assert.Equal(2, res.Value!.Totals.ApprovedDays);
    }

    [Fact]
    public async Task Yearly_statistics_clips_cross_month_and_cross_year_boundaries_in_vietnam_time()
    {
        using var db = CreateDb();
        // Đơn 1: Vắt từ 31/01/2026 08:00 (+07) đến 01/02/2026 17:00 (+07)
        // Tháng 1 (tới 01/02 00:00): 16 giờ, 1 ngày (31/01); Tháng 2 (từ 01/02 00:00): 17 giờ, 1 ngày (01/02)
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerAId, WardCode = "W01", Status = "APPROVED",
            StartsAtUtc = VnUtc(2026, 1, 31, 8, 0),
            EndsAtUtc = VnUtc(2026, 2, 1, 17, 0),
            Reason = "Nghỉ gia đình"
        });
        // Đơn 2: Hai ca nghỉ được duyệt trong cùng ngày 15/03/2026 (08:00-12:00 và 13:00-17:00) -> 8 giờ, chỉ 1 ngày
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerAId, WardCode = "W01", Status = "APPROVED",
            StartsAtUtc = VnUtc(2026, 3, 15, 8, 0),
            EndsAtUtc = VnUtc(2026, 3, 15, 12, 0),
            Reason = "Nghỉ ca sáng"
        });
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerAId, WardCode = "W01", Status = "APPROVED",
            StartsAtUtc = VnUtc(2026, 3, 15, 13, 0),
            EndsAtUtc = VnUtc(2026, 3, 15, 17, 0),
            Reason = "Nghỉ ca chiều"
        });
        // Đơn 3: Cán bộ B bị từ chối và 1 đơn đang chờ
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerBId, WardCode = "W01", Status = "PENDING",
            StartsAtUtc = VnUtc(2026, 3, 20, 8, 0),
            EndsAtUtc = VnUtc(2026, 3, 20, 17, 0),
            Reason = "Chờ duyệt"
        });
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerBId, WardCode = "W01", Status = "REJECTED",
            StartsAtUtc = VnUtc(2026, 4, 2, 8, 0),
            EndsAtUtc = VnUtc(2026, 4, 2, 17, 0),
            Reason = "Từ chối"
        });
        AddShift(db, OfficerAId, 2026, 1, 31);
        AddShift(db, OfficerAId, 2026, 2, 1);
        AddShift(db, OfficerAId, 2026, 3, 15, 7, 12);
        AddShift(db, OfficerAId, 2026, 3, 15, 13, 17);
        await db.SaveChangesAsync();

        var service = new StaffingService(
            db,
            new FakeDirectory(WardOfficer(OfficerAId, "Nguyễn Văn A"), WardOfficer(OfficerBId, "Trần Thị B")),
            new MutableTime(new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.FromHours(7))),
            new ConfigurationBuilder().Build());

        var res = await service.LeaveStatistics(Manager, 2026, null, null, "tok", default);
        Assert.Null(res.Error);
        var view = res.Value!;
        Assert.Equal(2026, view.Year);
        Assert.Null(view.Month);
        Assert.Equal(5, view.Totals.TotalRequests);
        Assert.Equal(3, view.Totals.ApprovedRequests);
        Assert.Equal(1, view.Totals.PendingRequests);
        Assert.Equal(1, view.Totals.RejectedRequests);
        Assert.Equal(3, view.Totals.ApprovedDays); // 31/01, 01/02, 15/03
        Assert.Equal(41, view.Totals.ApprovedHours); // 16 + 17 + 8

        Assert.Equal(12, view.MonthlyBreakdown.Length);
        var jan = view.MonthlyBreakdown[0];
        var feb = view.MonthlyBreakdown[1];
        var mar = view.MonthlyBreakdown[2];
        Assert.Equal((1, 1, 16d), (jan.Month, jan.ApprovedDays, jan.ApprovedHours));
        Assert.Equal((2, 1, 17d), (feb.Month, feb.ApprovedDays, feb.ApprovedHours));
        Assert.Equal((3, 1, 8d), (mar.Month, mar.ApprovedDays, mar.ApprovedHours));
        Assert.Equal(1, mar.PendingRequests);

        Assert.Equal(2, view.ByOfficer.Length);
        var statsA = view.ByOfficer.Single(x => x.OfficerId == OfficerAId);
        Assert.Equal("Nguyễn Văn A", statsA.FullName);
        Assert.Equal(3, statsA.ApprovedDays);
        Assert.Equal(41, statsA.ApprovedHours);
    }

    [Fact]
    public async Task Officer_can_view_own_monthly_statistics_and_cannot_view_colleague()
    {
        using var db = CreateDb();
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerAId, WardCode = "W01", Status = "APPROVED",
            StartsAtUtc = VnUtc(2026, 12, 5, 8, 0),
            EndsAtUtc = VnUtc(2026, 12, 5, 17, 0),
            Reason = "Nghỉ cá nhân"
        });
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerBId, WardCode = "W01", Status = "APPROVED",
            StartsAtUtc = VnUtc(2026, 12, 6, 8, 0),
            EndsAtUtc = VnUtc(2026, 12, 6, 17, 0),
            Reason = "Nghỉ đồng nghiệp"
        });
        AddShift(db, OfficerAId, 2026, 12, 5);
        await db.SaveChangesAsync();

        var service = new StaffingService(
            db,
            new FakeDirectory(),
            new MutableTime(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(7))),
            new ConfigurationBuilder().Build());

        var own = await service.LeaveStatistics(OfficerA, 2026, 12, null, "tok", default);
        Assert.Null(own.Error);
        var s = Assert.Single(own.Value!.ByOfficer);
        Assert.Equal(OfficerAId, s.OfficerId);
        Assert.Equal(1, s.ApprovedDays);
        Assert.Equal(9, s.ApprovedHours);
        Assert.Empty(own.Value.MonthlyBreakdown);

        var forbidden = await service.LeaveStatistics(OfficerA, 2026, 12, OfficerBId, "tok", default);
        Assert.Equal(403, forbidden.Error!.Status);
    }
}
