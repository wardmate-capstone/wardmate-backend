using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WardMate.EventBus;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

public sealed class ShiftLeaveRequestTests
{
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid OfficerId = Guid.NewGuid();
    private static readonly Guid OtherOfficerId = Guid.NewGuid();
    private static readonly ReviewActor Manager = new(ManagerId, IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Lãnh đạo");
    private static readonly ReviewActor Officer = new(OfficerId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ A");
    private static readonly ReviewActor OtherOfficer = new(OtherOfficerId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ B");

    private sealed class FakeDirectory(params DispatchOfficer[] officers) : IDispatchDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult(officers);
    }

    private static DispatchOfficer Eligible(Guid id) =>
        new(id, "Cán bộ A", IsActive: true, "W01", ["FRONT_DESK_OFFICER"], [1], ["workflow.staffing.read"]);

    private static WorkflowDbContext CreateDb() => new(
        new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase("ShiftLeave_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static DateTimeOffset Vn(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(7));

    [Fact]
    public async Task Officer_requests_shift_leave_only_needs_reason_and_can_self_cancel_while_pending()
    {
        using var db = CreateDb();
        var shift = new OfficerShift
        {
            OfficerId = OfficerId, WardCode = "W01", Version = 1,
            StartsAtUtc = Vn(2026, 12, 10, 8, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 10, 12, 0).UtcDateTime
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 12, 8, 8, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(Eligible(OfficerId)));

        var created = await service.RequestChange(Officer, new(shift.Id, 1, "Có việc gia đình buổi sáng"), default);
        Assert.Null(created.Error);
        var req = Assert.IsType<ShiftChangeRequest>(created.Value);
        Assert.Equal("PENDING", req.Status);
        Assert.Equal(shift.StartsAtUtc, req.OriginalStart);
        Assert.Equal(shift.EndsAtUtc, req.OriginalEnd);

        // Cán bộ khác không được hủy
        var otherCancel = await service.DecideChange(OtherOfficer, req.Id, new("CANCELLED", "Hủy dùm"), "", default);
        Assert.Equal(404, otherCancel.Error!.Status);

        // Cán bộ không được tự duyệt
        var selfApprove = await service.DecideChange(Officer, req.Id, new("APPROVED", "Tự duyệt"), "", default);
        Assert.Equal(403, selfApprove.Error!.Status);

        // Chính chủ hủy đơn PENDING -> thành công, ca làm vẫn nguyên vẹn
        var cancelled = await service.DecideChange(Officer, req.Id, new("CANCELLED", "Đã thu xếp xong việc"), "", default);
        Assert.Null(cancelled.Error);
        var reqCancelled = Assert.IsType<ShiftChangeRequest>(cancelled.Value);
        Assert.Equal("CANCELLED", reqCancelled.Status);
        Assert.Null(reqCancelled.LeaveId);
        Assert.Null((await db.Shifts.SingleAsync(x => x.Id == shift.Id)).CancelledAtUtc);

        var outbox = await db.Outbox.OrderBy(x => x.CreatedAt).ToArrayAsync();
        Assert.Equal(2, outbox.Length);
        var lastEvent = JsonSerializer.Deserialize<WorkflowEvent>(outbox[1].Payload)!;
        Assert.Equal("SHIFT_CHANGE_DECIDED", lastEvent.Status);
        Assert.True(lastEvent.Staffing!.NotifyManagers);
    }

    [Fact]
    public async Task Manager_approves_shift_leave_cancels_shift_and_creates_approved_leave_on_both_sides()
    {
        using var db = CreateDb();
        var shift = new OfficerShift
        {
            OfficerId = OfficerId, WardCode = "W01", Version = 1,
            StartsAtUtc = Vn(2026, 12, 10, 8, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 10, 17, 0).UtcDateTime
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 12, 8, 8, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(Eligible(OfficerId)));

        var created = await service.RequestChange(Officer, new(shift.Id, 1, "Khám bệnh định kỳ"), default);
        var req = Assert.IsType<ShiftChangeRequest>(created.Value);

        var decided = await service.DecideChange(Manager, req.Id, new("APPROVED", "Đồng ý cho nghỉ ca ngày 10/12"), "tok", default);
        Assert.Null(decided.Error);
        var approved = Assert.IsType<ShiftChangeRequest>(decided.Value);
        Assert.Equal("APPROVED", approved.Status);
        Assert.NotNull(approved.LeaveId);

        // Ca làm bị hủy
        var savedShift = await db.Shifts.SingleAsync(x => x.Id == shift.Id);
        Assert.NotNull(savedShift.CancelledAtUtc);
        Assert.Equal(2, savedShift.Version);

        // Tạo bản ghi OfficerLeave APPROVED + Audit Decision tương ứng
        var leave = await db.Leaves.SingleAsync(x => x.Id == approved.LeaveId!.Value);
        Assert.Equal("APPROVED", leave.Status);
        Assert.Equal(shift.StartsAtUtc, leave.StartsAtUtc);
        Assert.Equal(shift.EndsAtUtc, leave.EndsAtUtc);
        Assert.Equal("Khám bệnh định kỳ", leave.Reason);
        Assert.Single(await db.LeaveDecisions.Where(x => x.LeaveId == leave.Id).ToArrayAsync());

        // Availability trong giờ ca đó trả về cả NO_ACTIVE_SHIFT và APPROVED_LEAVE
        var reasons = await StaffingLocks.Availability(db, OfficerId, "W01", Vn(2026, 12, 10, 9, 0).UtcDateTime, default);
        Assert.Equal(["NO_ACTIVE_SHIFT", "APPROVED_LEAVE"], reasons);
    }

    [Fact]
    public async Task RequestChange_rejects_overlap_with_existing_leave()
    {
        using var db = CreateDb();
        var shift = new OfficerShift
        {
            OfficerId = OfficerId, WardCode = "W01", Version = 1,
            StartsAtUtc = Vn(2026, 12, 11, 8, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 11, 17, 0).UtcDateTime
        };
        db.Shifts.Add(shift);
        db.Leaves.Add(new OfficerLeave
        {
            OfficerId = OfficerId, WardCode = "W01", Status = "PENDING",
            StartsAtUtc = Vn(2026, 12, 11, 8, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 11, 17, 0).UtcDateTime,
            Reason = "Đơn phép khác"
        });
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 12, 8, 8, 0));
        var service = new MonthlyScheduleService(db, clock, new FakeDirectory(Eligible(OfficerId)));

        var res = await service.RequestChange(Officer, new(shift.Id, 1, "Xin nghỉ trùng"), default);
        Assert.Equal(409, res.Error!.Status);
    }
}
