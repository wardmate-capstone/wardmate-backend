using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

// The same ward lock is used by scheduling, leave decisions and assignment writes.
public static class StaffingLocks
{
    public static Task Ward(WorkflowDbContext db, string ward, CancellationToken ct) =>
        db.Database.IsRelational()
            ? db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({ward}, 301))", ct)
            : Task.CompletedTask;

    public static async Task<string[]> Availability(WorkflowDbContext db, Guid officer, string? ward, DateTime now, CancellationToken ct, bool skipShiftCheck = false)
    {
        var hasActiveShift = skipShiftCheck || await db.Shifts.AnyAsync(x => x.OfficerId == officer && x.WardCode == ward && x.CancelledAtUtc == null && x.StartsAtUtc <= now && x.EndsAtUtc > now, ct);
        var hasApprovedLeave = await db.Leaves.AnyAsync(x => x.OfficerId == officer && x.WardCode == ward && x.Status == "APPROVED" && x.StartsAtUtc <= now && x.EndsAtUtc > now, ct);
        return FilterAvailabilityReasons(hasActiveShift, hasApprovedLeave, skipShiftCheck);
    }

    public static string[] FilterAvailabilityReasons(bool hasActiveShift, bool hasApprovedLeave, bool skipShiftCheck = false)
    {
        var reasons = new List<string>();
        if (!skipShiftCheck && !hasActiveShift)
            reasons.Add("NO_ACTIVE_SHIFT");
        if (hasApprovedLeave)
            reasons.Add("APPROVED_LEAVE");
        return reasons.ToArray();
    }

    /// <summary>
    /// WF-WS-14 + WF-WS-11 (sửa 16/12/2026): trả (mã, thông điệp) nếu khoảng xin nghỉ bắt đầu trong quá khứ
    /// hoặc không giao với ca làm nào; null nếu hợp lệ. Ngày lễ/không có ca nằm giữa khoảng nghỉ được bỏ qua.
    /// </summary>
    public static async Task<(string Code, string Message)?> LeaveWindowProblemAsync(
        WorkflowDbContext db,
        Guid officerId,
        string wardCode,
        DateTime startsAtUtc,
        DateTime endsAtUtc,
        DateTime nowUtc,
        CancellationToken ct)
    {
        if (LeaveRequestRules.StartsInPast(startsAtUtc, nowUtc))
            return (LeaveRequestRules.PastStartCode, LeaveRequestRules.PastStartMessage);
        var activeShifts = await db.Shifts.AsNoTracking()
            .Where(x => x.WardCode == wardCode
                && x.OfficerId == officerId
                && x.CancelledAtUtc == null
                && x.StartsAtUtc < endsAtUtc
                && x.EndsAtUtc > startsAtUtc)
            .Select(x => new ShiftDurationRules.Interval(x.Id, x.OfficerId, x.StartsAtUtc, x.EndsAtUtc))
            .ToArrayAsync(ct);
        return LeaveRequestRules.HasAnyShift(startsAtUtc, endsAtUtc, activeShifts)
            ? null
            : (LeaveRequestRules.NoShiftCode, LeaveRequestRules.NoShiftMessage);
    }

    /// <summary>Ngày đóng cửa còn hiệu lực (toàn quốc hoặc của phường) giao với khoảng thời gian, theo ngày UTC+07.</summary>
    public static async Task<DateOnly?> ClosureHitAsync(WorkflowDbContext db, string wardCode, DateTime startsAtUtc, DateTime endsAtUtc, CancellationToken ct)
    {
        var first = ShiftDurationRules.LocalDay(startsAtUtc);
        var last = ShiftDurationRules.InclusiveEndLocalDay(startsAtUtc, endsAtUtc);
        var dates = await db.CalendarClosures.AsNoTracking()
            .Where(x => x.CancelledAtUtc == null && (x.WardCode == null || x.WardCode == wardCode) && x.ClosureDate >= first && x.ClosureDate <= last)
            .Select(x => x.ClosureDate).OrderBy(x => x).ToArrayAsync(ct);
        return dates.Length == 0 ? null : dates[0];
    }
}

public sealed class StaffingService(WorkflowDbContext db, IDispatchDirectory directory, TimeProvider clock, IConfiguration config) : IStaffingService
{
    private static bool Manager(ReviewActor a) => a.IsManager && !string.IsNullOrWhiteSpace(a.WardCode);
    private static bool Officer(ReviewActor a) => a.CanMutate && !string.IsNullOrWhiteSpace(a.WardCode);
    private static WorkflowResult<T> Fail<T>(int status, string code, string text) => WorkflowResult<T>.Fail(status, "staffing." + code, text);
    private static bool Range(DateTimeOffset from, DateTimeOffset to) => to > from && to - from <= TimeSpan.FromDays(93);
    private static bool Reason(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Length <= 2000;
    public async Task<WorkflowResult<OfficerShift[]>> Shifts(ReviewActor a, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        if (!Manager(a) && !Officer(a)) return Fail<OfficerShift[]>(403, "forbidden", "Không có quyền xem lịch.");
        if (!Range(from, to)) return Fail<OfficerShift[]>(400, "invalid_range", "Khoảng thời gian phải tăng dần, tối đa 93 ngày.");
        return WorkflowResult<OfficerShift[]>.Ok(await db.Shifts.AsNoTracking().Where(x => x.WardCode == a.WardCode && (a.IsManager || x.OfficerId == a.Id) && x.StartsAtUtc < to.UtcDateTime && x.EndsAtUtc > from.UtcDateTime).OrderBy(x => x.StartsAtUtc).ToArrayAsync(ct));
    }
    public async Task<WorkflowResult<WardShiftView[]>> WardShifts(ReviewActor a, int year, int month, CancellationToken ct)
    {
        if (!Manager(a)) return Fail<WardShiftView[]>(403, "forbidden", "Chỉ Manager xem lịch toàn phường.");
        if (year < 2000 || year > 2100 || month < 1 || month > 12)
            return Fail<WardShiftView[]>(400, "invalid_month", "Năm phải từ 2000–2100, tháng từ 1–12.");
        var monthStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthEnd = monthStart.AddMonths(1);
        var shifts = await db.Shifts.AsNoTracking()
            .Where(x => x.WardCode == a.WardCode && x.StartsAtUtc < monthEnd && x.EndsAtUtc > monthStart)
            .OrderBy(x => x.StartsAtUtc).ThenBy(x => x.Id)
            .ToArrayAsync(ct);
        var grouped = shifts.GroupBy(x => x.OfficerId)
            .Select(g => new WardShiftView(g.Key, g.ToArray()))
            .OrderBy(v => v.OfficerId)
            .ToArray();
        return WorkflowResult<WardShiftView[]>.Ok(grouped);
    }
    public async Task<WorkflowResult<OfficerShift>> CreateShift(ReviewActor a, ShiftInput input, string token, CancellationToken ct)
    {
        if (!Manager(a)) return Fail<OfficerShift>(403, "forbidden", "Chỉ Manager quản lý lịch.");
        if (!Range(input.StartsAt, input.EndsAt) || input.EndsAt - input.StartsAt > TimeSpan.FromHours(24) || input.StartsAt.UtcDateTime < clock.GetUtcNow().UtcDateTime)
            return Fail<OfficerShift>(400, "invalid_range", "Ca làm phải bắt đầu trong tương lai, dài tối đa 24 giờ.");
        var target = (await directory.Officers(token, ct)).SingleOrDefault(x => x.Id == input.OfficerId);
        if (target is null || !target.IsActive || target.WardCode != a.WardCode || !target.Roles.Contains("FRONT_DESK_OFFICER") || target.Roles.Contains("MANAGER"))
            return Fail<OfficerShift>(422, "officer_ineligible", "Cần cán bộ hoạt động thuộc phường quản lý.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CalendarLocks.Read(db, ct);
        await StaffingLocks.Ward(db, a.WardCode!, ct);
        var start = input.StartsAt.UtcDateTime; var end = input.EndsAt.UtcDateTime;
        // WF-WS-15: giống công bố lịch tháng, ca rơi vào ngày đóng cửa/lễ cần Manager xác nhận ngoại lệ (allowClosure).
        if (!input.AllowClosure && await StaffingLocks.ClosureHitAsync(db, a.WardCode!, start, end, ct) is { } closureDay)
            return Fail<OfficerShift>(409, "closure", $"Ngày {closureDay:dd/MM/yyyy} là ngày đóng cửa/nghỉ lễ; gửi allowClosure=true nếu thật sự cần xếp ca.");
        var targetDay = ShiftDurationRules.LocalDay(start);
        var weekStart = ShiftDurationRules.WeekStart(targetDay);
        var weekEnd = ShiftDurationRules.WeekStart(ShiftDurationRules.InclusiveEndLocalDay(start, end)).AddDays(7);
        var weekStartUtc = ShiftDurationRules.UtcStartOfLocalDay(weekStart);
        var weekEndUtc = ShiftDurationRules.UtcStartOfLocalDay(weekEnd);
        var existingShifts = await db.Shifts.AsNoTracking()
            .Where(x => x.WardCode == a.WardCode && x.OfficerId == target.Id && x.CancelledAtUtc == null
                && x.StartsAtUtc < weekEndUtc && x.EndsAtUtc > weekStartUtc)
            .Select(x => new ShiftDurationRules.Interval(x.Id, x.OfficerId, x.StartsAtUtc, x.EndsAtUtc))
            .ToArrayAsync(ct);
        if (existingShifts.Any(x => x.StartsAtUtc < end && x.EndsAtUtc > start) ||
            await db.Leaves.AnyAsync(x => x.WardCode == a.WardCode && x.OfficerId == target.Id && x.Status == "APPROVED" && x.StartsAtUtc < end && x.EndsAtUtc > start, ct))
            return Fail<OfficerShift>(409, "overlap", "Ca làm trùng lịch hoặc nghỉ đã duyệt.");
        var projected = existingShifts.Append(new ShiftDurationRules.Interval(Guid.Empty, target.Id, start, end)).ToArray();
        var shiftLimitFailure = ShiftDurationRules.CheckDailyMaxShifts(projected.Where(x => ShiftDurationRules.LocalDay(x.StartsAtUtc) == targetDay));
        if (shiftLimitFailure is { } limitDay)
            return Fail<OfficerShift>(400, "daily_shift_limit_exceeded", $"Ngày {limitDay.Day:dd/MM/yyyy} cán bộ chỉ được xếp tối đa {ShiftDurationRules.MaxDailyShifts} ca làm việc.");
        var dailyFailure = ShiftDurationRules.CheckDailyMaximum(projected, ShiftDurationRules.DaysCovered(start, end));
        if (dailyFailure is { } day)
            return Fail<OfficerShift>(400, "daily_hours_exceeded", $"Tổng thời lượng ca làm trong ngày {day.Day:dd/MM/yyyy} không được vượt quá 8 giờ.");
        var weeklyFailure = ShiftDurationRules.CheckWeeklyMaximum(projected, ShiftDurationRules.CoveredWeeks(start, end));
        if (weeklyFailure is { } week)
            return Fail<OfficerShift>(400, "weekly_hours_exceeded", $"Tổng thời lượng ca làm trong tuần từ {week.WeekStart:dd/MM/yyyy} đến {week.WeekStart.AddDays(6):dd/MM/yyyy} không được vượt quá 48 giờ.");
        var item = new OfficerShift { OfficerId = target.Id, WardCode = a.WardCode!, StartsAtUtc = start, EndsAtUtc = end, CreatedBy = a.Id, CreatedAtUtc = clock.GetUtcNow().UtcDateTime };
        db.Shifts.Add(item);
        WorkflowOutboxCapture.Staffing(db,item.WardCode,item.Id,item.OfficerId,"SHIFT_CHANGED",false,item.CreatedAtUtc);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return WorkflowResult<OfficerShift>.Ok(item);
    }
    public async Task<WorkflowResult<OfficerShift>> CancelShift(ReviewActor a, Guid id, StaffingReason input, CancellationToken ct)
    {
        if (!Manager(a)) return Fail<OfficerShift>(403, "forbidden", "Chỉ Manager quản lý lịch.");
        if (!Reason(input.Reason)) return Fail<OfficerShift>(400, "reason_required", "Cần lý do tối đa 2000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await StaffingLocks.Ward(db, a.WardCode!, ct);
        var item = await db.Shifts.SingleOrDefaultAsync(x => x.Id == id && x.WardCode == a.WardCode, ct);
        if (item is null) return Fail<OfficerShift>(404, "not_found", "Không tìm thấy ca làm trong phường.");
        if (item.CancelledAtUtc != null || item.EndsAtUtc <= clock.GetUtcNow().UtcDateTime) return Fail<OfficerShift>(409, "invalid_status", "Ca đã hủy hoặc đã kết thúc.");
        item.CancelledBy = a.Id; item.CancelledAtUtc = clock.GetUtcNow().UtcDateTime; item.CancellationReason = input.Reason.Trim();
        item.Version++;
        WorkflowOutboxCapture.Staffing(db,item.WardCode,item.Id,item.OfficerId,"SHIFT_CHANGED",false,item.CancelledAtUtc.Value);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return WorkflowResult<OfficerShift>.Ok(item);
    }
    public async Task<WorkflowResult<OfficerLeave[]>> Leaves(ReviewActor a, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        if (!Manager(a) && !Officer(a)) return Fail<OfficerLeave[]>(403, "forbidden", "Không có quyền xem nghỉ phép.");
        if (!Range(from, to)) return Fail<OfficerLeave[]>(400, "invalid_range", "Khoảng thời gian phải tăng dần, tối đa 93 ngày.");
        return WorkflowResult<OfficerLeave[]>.Ok(await db.Leaves.AsNoTracking().Where(x => x.WardCode == a.WardCode && (a.IsManager || x.OfficerId == a.Id) && x.StartsAtUtc < to.UtcDateTime && x.EndsAtUtc > from.UtcDateTime).OrderBy(x => x.StartsAtUtc).ToArrayAsync(ct));
    }
    public async Task<WorkflowResult<LeaveStatisticsView>> LeaveStatistics(ReviewActor a, int year, int? month, Guid? officerId, string token, CancellationToken ct)
    {
        if (!Manager(a) && !Officer(a)) return Fail<LeaveStatisticsView>(403, "forbidden", "Không có quyền xem thống kê nghỉ phép.");
        if (year is < 2000 or > 2100 || month is < 1 or > 12)
            return Fail<LeaveStatisticsView>(400, "invalid_period", "Năm phải từ 2000–2100, tháng từ 1–12.");
        if (!a.IsManager && officerId.HasValue && officerId.Value != a.Id)
            return Fail<LeaveStatisticsView>(403, "forbidden", "Cán bộ chỉ được xem thống kê nghỉ phép của chính mình.");

        var localStart = month.HasValue ? new DateOnly(year, month.Value, 1) : new DateOnly(year, 1, 1);
        var localEnd = month.HasValue ? localStart.AddMonths(1) : localStart.AddYears(1);
        var periodStartUtc = ShiftDurationRules.UtcStartOfLocalDay(localStart);
        var periodEndUtc = ShiftDurationRules.UtcStartOfLocalDay(localEnd);

        var targetOfficerId = a.IsManager ? officerId : a.Id;
        IReadOnlyDictionary<Guid, string?> names;
        Guid[] baseIds;
        if (a.IsManager)
        {
            var directoryOfficers = (await directory.Officers(token, ct))
                .Where(x => x.WardCode == a.WardCode && x.Roles.Contains("FRONT_DESK_OFFICER") && !x.Roles.Contains("MANAGER"))
                .ToArray();
            names = directoryOfficers.ToDictionary(x => x.Id, x => x.FullName);
            baseIds = officerId.HasValue ? [officerId.Value] : directoryOfficers.Select(x => x.Id).ToArray();
        }
        else
        {
            names = new Dictionary<Guid, string?> { [a.Id] = a.FullName };
            baseIds = [a.Id];
        }

        var leaves = await db.Leaves.AsNoTracking()
            .Where(x => x.WardCode == a.WardCode
                && (!targetOfficerId.HasValue || x.OfficerId == targetOfficerId.Value)
                && x.StartsAtUtc < periodEndUtc && x.EndsAtUtc > periodStartUtc)
            .OrderBy(x => x.StartsAtUtc)
            .ToArrayAsync(ct);

        if (a.IsManager && officerId.HasValue && !names.ContainsKey(officerId.Value) && leaves.Length == 0)
            return Fail<LeaveStatisticsView>(404, "not_found", "Không tìm thấy cán bộ trong phường.");

        var approvedLeaveIds = leaves.Where(x => x.Status == "APPROVED").Select(x => x.Id).ToHashSet();
        var approvedLeaveShiftIds = approvedLeaveIds.Count == 0
            ? new HashSet<Guid>()
            : (await db.ShiftChanges.AsNoTracking()
                .Where(x => x.WardCode == a.WardCode && x.Status == "APPROVED" && x.LeaveId != null && approvedLeaveIds.Contains(x.LeaveId.Value))
                .Select(x => x.ShiftId)
                .ToArrayAsync(ct)).ToHashSet();
        var relevantShifts = await db.Shifts.AsNoTracking()
            .Where(x => x.WardCode == a.WardCode
                && (!targetOfficerId.HasValue || x.OfficerId == targetOfficerId.Value)
                && (x.CancelledAtUtc == null || approvedLeaveShiftIds.Contains(x.Id) || (x.CancelledByLeaveId != null && approvedLeaveIds.Contains(x.CancelledByLeaveId.Value)))
                && x.StartsAtUtc < periodEndUtc && x.EndsAtUtc > periodStartUtc)
            .Select(x => new LeaveStatisticsCalculator.ShiftSlice(x.OfficerId, x.StartsAtUtc, x.EndsAtUtc))
            .ToArrayAsync(ct);

        return WorkflowResult<LeaveStatisticsView>.Ok(
            LeaveStatisticsCalculator.Compute(year, month, a.WardCode!, leaves, names, baseIds, relevantShifts));
    }
    public async Task<WorkflowResult<LeaveDetailView>> LeaveDetail(ReviewActor a, Guid id, CancellationToken ct)
    {
        if (!Manager(a) && !Officer(a)) return Fail<LeaveDetailView>(403, "forbidden", "Không có quyền xem đơn nghỉ.");
        var leave = await db.Leaves.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.WardCode == a.WardCode &&
            (a.IsManager || x.OfficerId == a.Id), ct);
        if (leave is null) return Fail<LeaveDetailView>(404, "not_found", "Không tìm thấy đơn trong phạm vi.");
        var revision = await (from draft in db.LeaveDrafts.AsNoTracking()
            join file in db.LeaveRevisions on draft.CurrentRevisionId equals file.Id
            where draft.SubmittedLeaveId == leave.Id select new { file.Id, file.Sha256 }).SingleOrDefaultAsync(ct);
        return WorkflowResult<LeaveDetailView>.Ok(new(leave, revision != null, revision?.Id, revision?.Sha256));
    }

    public async Task<WorkflowResult<LeaveShiftImpact[]>> ShiftImpact(ReviewActor a, Guid id, CancellationToken ct)
    {
        if (!Manager(a)) return Fail<LeaveShiftImpact[]>(403, "forbidden", "Chỉ Manager xem ca cần bố trí lại.");
        var leave = await db.Leaves.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.WardCode == a.WardCode, ct);
        if (leave is null) return Fail<LeaveShiftImpact[]>(404, "not_found", "Không tìm thấy đơn trong phạm vi.");
        var shifts = await db.Shifts.AsNoTracking().Where(x => x.WardCode == leave.WardCode && x.OfficerId == leave.OfficerId &&
                x.CancelledAtUtc == null && x.StartsAtUtc < leave.EndsAtUtc && x.EndsAtUtc > leave.StartsAtUtc)
            .OrderBy(x => x.StartsAtUtc).ThenBy(x => x.Id)
            .Select(x => new LeaveShiftImpact(x.Id, x.StartsAtUtc, x.EndsAtUtc,
                x.StartsAtUtc > leave.StartsAtUtc ? x.StartsAtUtc : leave.StartsAtUtc,
                x.EndsAtUtc < leave.EndsAtUtc ? x.EndsAtUtc : leave.EndsAtUtc)).ToArrayAsync(ct);
        return WorkflowResult<LeaveShiftImpact[]>.Ok(shifts);
    }

    public async Task<WorkflowResult<OfficerLeave>> RequestLeave(ReviewActor a, LeaveInput input, CancellationToken ct)
    {
        if (!Officer(a)) return Fail<OfficerLeave>(403, "forbidden", "Chỉ cán bộ gửi yêu cầu nghỉ của mình.");
        if (LeaveTemplateSettings.Read(config, a.WardCode!).WordRequired)
            return Fail<OfficerLeave>(409, "word_required", "Phường yêu cầu soạn và nộp đơn nghỉ Word từ bản nháp.");
        if (!Range(input.StartsAt, input.EndsAt) || input.EndsAt.UtcDateTime <= clock.GetUtcNow().UtcDateTime || !Reason(input.Reason))
            return Fail<OfficerLeave>(400, "invalid_input", "Cần khoảng nghỉ chưa kết thúc, tối đa 93 ngày và lý do tối đa 2000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await StaffingLocks.Ward(db, a.WardCode!, ct);
        var start = input.StartsAt.UtcDateTime; var end = input.EndsAt.UtcDateTime;
        if (await StaffingLocks.LeaveWindowProblemAsync(db, a.Id, a.WardCode!, start, end, clock.GetUtcNow().UtcDateTime, ct) is { } problem)
            return Fail<OfficerLeave>(400, problem.Code, problem.Message);
        var quotaError = await LeaveQuotaService.ValidateAgainstQuotaAsync(db, a.WardCode!, a.Id, start, end, includePending: true, ct: ct);
        if (quotaError is not null)
            return Fail<OfficerLeave>(400, quotaError.Code, quotaError.Message);
        if (await db.Leaves.AnyAsync(x => x.OfficerId == a.Id && x.WardCode == a.WardCode && (x.Status == "PENDING" || x.Status == "APPROVED") && x.StartsAtUtc < end && x.EndsAtUtc > start, ct))
            return Fail<OfficerLeave>(409, "overlap", "Đã có yêu cầu nghỉ đang chờ hoặc đã duyệt trùng thời gian.");
        var item = new OfficerLeave { OfficerId = a.Id, WardCode = a.WardCode!, StartsAtUtc = start, EndsAtUtc = end, Reason = input.Reason.Trim(), CreatedAtUtc = clock.GetUtcNow().UtcDateTime };
        db.Leaves.Add(item);
        WorkflowOutboxCapture.Staffing(db,item.WardCode,item.Id,item.OfficerId,"LEAVE_SUBMITTED",true,item.CreatedAtUtc);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return WorkflowResult<OfficerLeave>.Ok(item);
    }
    public async Task<WorkflowResult<OfficerLeave>> DecideLeave(ReviewActor a, Guid id, LeaveDecisionInput input, CancellationToken ct)
    {
        if (!Manager(a) && !Officer(a)) return Fail<OfficerLeave>(403, "forbidden", "Không có quyền thao tác nghỉ phép.");
        if (input.Decision is not ("APPROVED" or "REJECTED" or "CANCELLED") || !Reason(input.Reason)) return Fail<OfficerLeave>(400, "invalid_input", "Quyết định hoặc lý do không hợp lệ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await StaffingLocks.Ward(db, a.WardCode!, ct);
        var item = await db.Leaves.SingleOrDefaultAsync(x => x.Id == id && x.WardCode == a.WardCode && (a.IsManager || x.OfficerId == a.Id), ct);
        if (item is null) return Fail<OfficerLeave>(404, "not_found", "Không tìm thấy yêu cầu nghỉ.");
        if (a.Id == item.OfficerId && input.Decision != "CANCELLED" || !a.IsManager && input.Decision != "CANCELLED") return Fail<OfficerLeave>(403, "forbidden", "Không được tự duyệt nghỉ.");
        if (item.Version != input.ExpectedVersion || item.EndsAtUtc <= clock.GetUtcNow().UtcDateTime ||
            (item.Status != "PENDING" && !(a.IsManager && item.Status == "APPROVED" && input.Decision == "CANCELLED")))
            return Fail<OfficerLeave>(409, "version_or_status", "Yêu cầu đã thay đổi, hết hạn hoặc không cho phép quyết định này.");
        if (input.Decision == "APPROVED")
        {
            var quotaError = await LeaveQuotaService.ValidateAgainstQuotaAsync(db, item.WardCode, item.OfficerId, item.StartsAtUtc, item.EndsAtUtc, includePending: false, excludeLeaveId: item.Id, ct: ct);
            if (quotaError is not null)
                return Fail<OfficerLeave>(409, quotaError.Code, quotaError.Message);
        }
        db.LeaveDecisions.Add(new OfficerLeaveDecision { LeaveId = item.Id, ActorId = a.Id, Version = item.Version + 1, FromStatus = item.Status,
            ToStatus = input.Decision, Reason = input.Reason.Trim(), CreatedAtUtc = clock.GetUtcNow().UtcDateTime });
        var wasApproved = item.Status == "APPROVED";
        item.Status = input.Decision; item.Version++; item.DecidedBy = a.Id; item.DecidedAtUtc = clock.GetUtcNow().UtcDateTime; item.DecisionReason = input.Reason.Trim();
        // WF-WS-16: duyệt nghỉ thì hủy ca nằm trọn trong khoảng nghỉ (giữ liên kết để thống kê/hạn mức vẫn tính);
        // Manager hủy đơn đã duyệt thì khôi phục các ca chưa bắt đầu.
        if (input.Decision == "APPROVED")
            await ShiftAutoCancel.ForLeaveAsync(db, item, a.Id, item.DecidedAtUtc.Value, ct);
        else if (wasApproved && input.Decision == "CANCELLED")
            await ShiftAutoCancel.RestoreForLeaveAsync(db, item.Id, item.DecidedAtUtc.Value, ct);
        WorkflowOutboxCapture.Staffing(db,item.WardCode,item.Id,item.OfficerId,"LEAVE_DECIDED",!a.IsManager,item.DecidedAtUtc.Value);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return WorkflowResult<OfficerLeave>.Ok(item);
    }
    public async Task<WorkflowResult<DispatchApplication[]>> Impact(ReviewActor a, Guid id, CancellationToken ct)
    {
        if (!Manager(a)) return Fail<DispatchApplication[]>(403, "forbidden", "Chỉ Manager xem hồ sơ cần bàn giao.");
        var leave = await db.Leaves.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.WardCode == a.WardCode, ct);
        if (leave is null) return Fail<DispatchApplication[]>(404, "not_found", "Không tìm thấy yêu cầu nghỉ.");
        return WorkflowResult<DispatchApplication[]>.Ok(await db.Applications.AsNoTracking().Where(x => x.WardCode == a.WardCode && x.UserId != a.Id && x.AssignedOfficerId == leave.OfficerId && (x.Status == "SUBMITTED" || x.Status == "UNDER_REVIEW" || x.Status == "NEED_REVISION" || x.Status == "DOCUMENTS_READY"))
            .OrderBy(x => x.DueAtUtc).Select(x => new DispatchApplication(x.Id, x.ApplicationCode, x.ProcedureId, x.ProcedureTitle, x.Status, x.AssignedOfficerId, x.AssignedOfficerId == null ? null : x.AssignedOfficerName, x.AssignmentVersion, x.CategoryId)).ToArrayAsync(ct));
    }
    public async Task<WorkflowResult<OfficerLeaveDecision[]>> LeaveHistory(ReviewActor a, Guid id, CancellationToken ct)
    {
        if (!Manager(a) && !Officer(a)) return Fail<OfficerLeaveDecision[]>(403, "forbidden", "Không có quyền xem lịch sử nghỉ.");
        if (!await db.Leaves.AnyAsync(x => x.Id == id && x.WardCode == a.WardCode && (a.IsManager || x.OfficerId == a.Id), ct))
            return Fail<OfficerLeaveDecision[]>(404, "not_found", "Không tìm thấy yêu cầu nghỉ trong phạm vi.");
        return WorkflowResult<OfficerLeaveDecision[]>.Ok(await db.LeaveDecisions.AsNoTracking().Where(x => x.LeaveId == id).OrderBy(x => x.Version).ToArrayAsync(ct));
    }
}
