using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

/// <summary>
/// WF-WS-15/16: hủy ca tự động khi khai báo ngày đóng cửa/lễ hoặc khi duyệt nghỉ, và khôi phục khi hủy ngày đóng cửa
/// hoặc Manager hủy đơn nghỉ đã duyệt. Người gọi giữ giao dịch và khóa (CalendarLocks trước StaffingLocks.Ward).
/// </summary>
public static class ShiftAutoCancel
{
    private static void Cancel(WorkflowDbContext db, OfficerShift s, Guid actor, DateTime now, string reason)
    {
        s.CancelledAtUtc = now; s.CancelledBy = actor; s.CancellationReason = reason.Length > 2000 ? reason[..2000] : reason; s.Version++;
        WorkflowOutboxCapture.Staffing(db, s.WardCode, s.Id, s.OfficerId, "SHIFT_CHANGED", false, now);
    }

    private static void Restore(WorkflowDbContext db, OfficerShift s, DateTime now)
    {
        s.CancelledAtUtc = null; s.CancelledBy = null; s.CancellationReason = null;
        s.CancelledByLeaveId = null; s.CancelledByClosureId = null; s.Version++;
        WorkflowOutboxCapture.Staffing(db, s.WardCode, s.Id, s.OfficerId, "SHIFT_CHANGED", false, now);
    }

    /// <summary>Hủy các ca chưa bắt đầu, bắt đầu trong ngày đóng cửa (UTC+07) của phường đó hoặc mọi phường nếu toàn quốc.</summary>
    public static async Task<int> ForClosureAsync(WorkflowDbContext db, CalendarClosure closure, Guid actor, DateTime now, CancellationToken ct)
    {
        var from = closure.EffectiveFromUtc > now ? closure.EffectiveFromUtc : now;
        var dayEnd = ShiftDurationRules.UtcStartOfLocalDay(closure.ClosureDate.AddDays(1));
        var shifts = await db.Shifts
            .Where(x => x.CancelledAtUtc == null && (closure.WardCode == null || x.WardCode == closure.WardCode)
                && x.StartsAtUtc >= from && x.StartsAtUtc < dayEnd)
            .OrderBy(x => x.WardCode).ThenBy(x => x.Id).ToArrayAsync(ct);
        foreach (var s in shifts)
        {
            Cancel(db, s, actor, now, $"Ngày đóng cửa/nghỉ lễ {closure.ClosureDate:dd/MM/yyyy}: {closure.Reason}");
            s.CancelledByClosureId = closure.Id;
        }
        return shifts.Length;
    }

    /// <summary>Khôi phục ca chưa bắt đầu đã bị hủy bởi ngày đóng cửa, nếu cán bộ không có ca khác/nghỉ đã duyệt trùng giờ.</summary>
    public static async Task<int> RestoreForClosureAsync(WorkflowDbContext db, Guid closureId, DateTime now, CancellationToken ct)
    {
        var shifts = await db.Shifts.Where(x => x.CancelledByClosureId == closureId && x.StartsAtUtc > now).ToArrayAsync(ct);
        var others = await db.CalendarClosures.AsNoTracking().Where(x => x.Id != closureId && x.CancelledAtUtc == null)
            .Select(x => new { x.WardCode, x.ClosureDate }).ToArrayAsync(ct);
        var free = shifts.Where(s => !others.Any(c => (c.WardCode == null || c.WardCode == s.WardCode) && c.ClosureDate == ShiftDurationRules.LocalDay(s.StartsAtUtc))).ToArray();
        return await RestoreFree(db, free, now, null, ct);
    }

    /// <summary>Hủy các ca chưa kết thúc nằm trọn trong khoảng nghỉ đã duyệt; ca chỉ giao một phần được giữ.</summary>
    public static async Task<int> ForLeaveAsync(WorkflowDbContext db, OfficerLeave leave, Guid actor, DateTime now, CancellationToken ct)
    {
        var shifts = await db.Shifts
            .Where(x => x.CancelledAtUtc == null && x.WardCode == leave.WardCode && x.OfficerId == leave.OfficerId
                && x.StartsAtUtc >= leave.StartsAtUtc && x.EndsAtUtc <= leave.EndsAtUtc && x.EndsAtUtc > now)
            .OrderBy(x => x.StartsAtUtc).ToArrayAsync(ct);
        foreach (var s in shifts)
        {
            Cancel(db, s, actor, now, $"Nghỉ đã duyệt: {leave.Reason}");
            s.CancelledByLeaveId = leave.Id;
        }
        return shifts.Length;
    }

    /// <summary>Khôi phục ca chưa bắt đầu đã bị hủy bởi đơn nghỉ khi Manager hủy đơn đã duyệt.</summary>
    public static async Task<int> RestoreForLeaveAsync(WorkflowDbContext db, Guid leaveId, DateTime now, CancellationToken ct)
    {
        var shifts = await db.Shifts.Where(x => x.CancelledByLeaveId == leaveId && x.StartsAtUtc > now).ToArrayAsync(ct);
        return await RestoreFree(db, shifts, now, leaveId, ct);
    }

    private static async Task<int> RestoreFree(WorkflowDbContext db, OfficerShift[] shifts, DateTime now, Guid? excludeLeaveId, CancellationToken ct)
    {
        var restored = 0;
        foreach (var s in shifts.OrderBy(x => x.StartsAtUtc))
        {
            var busy = await db.Shifts.AnyAsync(x => x.Id != s.Id && x.CancelledAtUtc == null && x.OfficerId == s.OfficerId && x.WardCode == s.WardCode
                    && x.StartsAtUtc < s.EndsAtUtc && x.EndsAtUtc > s.StartsAtUtc, ct)
                || await db.Leaves.AnyAsync(x => x.OfficerId == s.OfficerId && x.Id != excludeLeaveId && x.WardCode == s.WardCode && x.Status == "APPROVED"
                    && x.StartsAtUtc < s.EndsAtUtc && x.EndsAtUtc > s.StartsAtUtc, ct);
            if (busy) continue;
            Restore(db, s, now);
            restored++;
        }
        return restored;
    }
}
