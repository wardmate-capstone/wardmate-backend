using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

public sealed class ShiftDurationValidationTests
{
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid OfficerId = Guid.NewGuid();
    private static readonly ReviewActor Manager = new(ManagerId, IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Lãnh đạo");

    private sealed class FakeDirectory(params DispatchOfficer[] officers) : IDispatchDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult(officers);
    }

    private static DispatchOfficer EligibleOfficer(Guid id) =>
        new(id, "Cán bộ A", IsActive: true, "W01", ["FRONT_DESK_OFFICER"], [1], ["workflow.staffing.read"]);

    private static WorkflowDbContext CreateDb() => new(
        new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase("ShiftDuration_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static DateTimeOffset Vn(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(7));

    private static string Fingerprint(IEnumerable<ScheduleSlot> slots) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(slots.OrderBy(s => s.ShiftId)
            .Select(s => new { s.ShiftId, s.OfficerId, Start = s.StartsAt.UtcTicks, End = s.EndsAt.UtcTicks, s.ShiftVersion }))));

    [Fact]
    public async Task CreateShift_Under_8_hours_in_day_returns_400()
    {
        using var db = CreateDb();
        var clock = new MutableTime(Vn(2026, 12, 1, 7, 0));
        var service = new StaffingService(db, new FakeDirectory(EligibleOfficer(OfficerId)), clock, new ConfigurationBuilder().Build());

        var result = await service.CreateShift(Manager, new(OfficerId, Vn(2026, 12, 2, 8, 0), Vn(2026, 12, 2, 15, 30)), "tok", default);

        Assert.NotNull(result.Error);
        Assert.Equal(400, result.Error.Status);
        Assert.Equal("staffing.daily_hours_insufficient", result.Error.Code);
    }

    [Fact]
    public async Task CreateShift_Exact_8_hours_succeeds()
    {
        using var db = CreateDb();
        var clock = new MutableTime(Vn(2026, 12, 1, 7, 0));
        var service = new StaffingService(db, new FakeDirectory(EligibleOfficer(OfficerId)), clock, new ConfigurationBuilder().Build());

        var result = await service.CreateShift(Manager, new(OfficerId, Vn(2026, 12, 2, 8, 0), Vn(2026, 12, 2, 16, 0)), "tok", default);

        Assert.Null(result.Error);
        Assert.NotNull(result.Value);
    }

    [Fact]
    public async Task CreateShift_Exceeding_48_hours_in_same_week_returns_400()
    {
        using var db = CreateDb();
        // Tuần 2026-11-30 (Thứ Hai) -> 2026-12-06 (Chủ Nhật): 5 ngày x 9h = 45h sẵn có.
        for (var d = 0; d < 5; d++)
        {
            var day = new DateOnly(2026, 11, 30).AddDays(d);
            db.Shifts.Add(new OfficerShift
            {
                OfficerId = OfficerId, WardCode = "W01",
                StartsAtUtc = new DateTimeOffset(day.ToDateTime(new TimeOnly(8, 0)), TimeSpan.FromHours(7)).UtcDateTime,
                EndsAtUtc = new DateTimeOffset(day.ToDateTime(new TimeOnly(17, 0)), TimeSpan.FromHours(7)).UtcDateTime
            });
        }
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 11, 29, 8, 0));
        var service = new StaffingService(db, new FakeDirectory(EligibleOfficer(OfficerId)), clock, new ConfigurationBuilder().Build());

        // Thêm 8h vào Thứ Bảy 2026-12-05 -> 45 + 8 = 53h > 48h -> bị chặn
        var exceeded = await service.CreateShift(Manager, new(OfficerId, Vn(2026, 12, 5, 8, 0), Vn(2026, 12, 5, 16, 0)), "tok", default);
        Assert.NotNull(exceeded.Error);
        Assert.Equal(400, exceeded.Error.Status);
        Assert.Equal("staffing.weekly_hours_exceeded", exceeded.Error.Code);

        // Tuần mới (Thứ Hai 2026-12-07) -> 8h trong tuần mới -> hợp lệ
        var nextWeek = await service.CreateShift(Manager, new(OfficerId, Vn(2026, 12, 7, 8, 0), Vn(2026, 12, 7, 16, 0)), "tok", default);
        Assert.Null(nextWeek.Error);
    }

    [Fact]
    public async Task MonthlyDraft_Split_two_4h_shifts_same_day_totals_8h_and_succeeds()
    {
        using var db = CreateDb();
        var clock = new MutableTime(Vn(2026, 12, 1, 7, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(EligibleOfficer(OfficerId)));
        var month = new DateOnly(2026, 12, 1);

        var slots = new[]
        {
            new ScheduleSlot(Guid.NewGuid(), OfficerId, Vn(2026, 12, 2, 8, 0), Vn(2026, 12, 2, 12, 0)),
            new ScheduleSlot(Guid.NewGuid(), OfficerId, Vn(2026, 12, 2, 13, 0), Vn(2026, 12, 2, 17, 0))
        };

        var res = await service.Draft(Manager, month, new(0, Fingerprint([]), slots, "Xếp 2 ca/ngày đủ 8h"), default);
        Assert.Null(res.Error);
    }

    [Fact]
    public async Task MonthlyDraft_Detects_weekly_exceed_across_month_boundary_and_rejects_modified_short_day()
    {
        using var db = CreateDb();
        // Ngày 2026-11-30 (Thứ Hai, thuộc tháng 11) đã có 9h
        db.Shifts.Add(new OfficerShift
        {
            OfficerId = OfficerId, WardCode = "W01",
            StartsAtUtc = Vn(2026, 11, 30, 8, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 11, 30, 17, 0).UtcDateTime
        });
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 11, 29, 8, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(EligibleOfficer(OfficerId)));
        var month = new DateOnly(2026, 12, 1);

        // Thêm 5 ngày (01..05/12) x 9h = 45h -> cùng tuần với 30/11 (9h) => 54h > 48h, đồng thời thêm 07/12 chỉ 4h -> < 8h
        var slots = new List<ScheduleSlot>();
        for (var d = 1; d <= 5; d++)
            slots.Add(new ScheduleSlot(Guid.NewGuid(), OfficerId, Vn(2026, 12, d, 8, 0), Vn(2026, 12, d, 17, 0)));
        slots.Add(new ScheduleSlot(Guid.NewGuid(), OfficerId, Vn(2026, 12, 7, 8, 0), Vn(2026, 12, 7, 12, 0)));

        var res = await service.Draft(Manager, month, new(0, Fingerprint([]), slots.ToArray(), "Test conflicts"), default);
        Assert.NotNull(res.Error);
        Assert.Equal(409, res.Error.Status);
        var details = Assert.IsType<string[]>(res.Error.Details);
        Assert.Contains(details, x => x == $"DAILY_HOURS_INSUFFICIENT:{OfficerId}:2026-12-07");
        Assert.Contains(details, x => x == $"WEEKLY_HOURS_EXCEEDED:{OfficerId}:2026-11-30");
    }

    [Fact]
    public async Task MonthlyDraft_Preserves_untouched_day_with_remaining_4h_after_approved_shift_leave()
    {
        using var db = CreateDb();
        // Ngày 2026-12-02 trước đó có 2 ca (4h sáng + 4h chiều); ca sáng đã bị hủy do duyệt nghỉ phép, chỉ còn ca chiều 4h
        var afternoon = new OfficerShift
        {
            Id = Guid.NewGuid(), OfficerId = OfficerId, WardCode = "W01", Version = 1,
            StartsAtUtc = Vn(2026, 12, 2, 13, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 2, 17, 0).UtcDateTime
        };
        db.Shifts.Add(afternoon);
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 12, 1, 7, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(EligibleOfficer(OfficerId)));
        var month = new DateOnly(2026, 12, 1);

        var currentSlots = new[] { new ScheduleSlot(afternoon.Id, OfficerId, new(afternoon.StartsAtUtc), new(afternoon.EndsAtUtc), 1) };
        var newSlots = new[]
        {
            currentSlots[0],
            new ScheduleSlot(Guid.NewGuid(), OfficerId, Vn(2026, 12, 3, 8, 0), Vn(2026, 12, 3, 17, 0))
        };

        var res = await service.Draft(Manager, month, new(0, Fingerprint(currentSlots), newSlots, "Sửa ngày khác"), default);
        Assert.Null(res.Error);
    }
}
