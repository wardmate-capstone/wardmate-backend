namespace WardMate.Services.ApplicationWorkflow.Application;

/// <summary>
/// Kiểm tra quy tắc thời lượng ca làm theo giờ Việt Nam (UTC+07:00):
/// thời giờ làm việc bình thường không quá 8 giờ trong 1 ngày và không quá 48 giờ trong 1 tuần (Thứ Hai–Chủ Nhật).
/// Giờ của ca vắt qua nửa đêm được chia theo từng ngày lịch.
/// </summary>
public static class ShiftDurationRules
{
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    public static readonly TimeSpan MaximumDailyDuration = TimeSpan.FromHours(8);
    public static readonly TimeSpan MaximumWeeklyDuration = TimeSpan.FromHours(48);
    public const int MaxDailyShifts = 2;

    public sealed record Interval(Guid ShiftId, Guid OfficerId, DateTime StartsAtUtc, DateTime EndsAtUtc);

    public static (DateOnly Day, int Count)? CheckDailyMaxShifts(IEnumerable<Interval> dayShifts)
    {
        foreach (var group in dayShifts.GroupBy(x => LocalDay(x.StartsAtUtc)).OrderBy(g => g.Key))
        {
            var count = group.Count();
            if (count > MaxDailyShifts) return (group.Key, count);
        }
        return null;
    }

    public static DateOnly LocalDay(DateTime utcTime)
    {
        var utc = DateTime.SpecifyKind(utcTime, DateTimeKind.Utc);
        return DateOnly.FromDateTime(new DateTimeOffset(utc).ToOffset(VietnamOffset).DateTime);
    }

    public static DateOnly LocalDay(DateTimeOffset time) =>
        DateOnly.FromDateTime(time.ToOffset(VietnamOffset).DateTime);

    public static DateTime UtcStartOfLocalDay(DateOnly day) =>
        new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), VietnamOffset).UtcDateTime;

    public static DateOnly WeekStart(DateOnly day)
    {
        var delta = ((int)day.DayOfWeek + 6) % 7;
        return day.AddDays(-delta);
    }

    public static DateOnly InclusiveEndLocalDay(DateTime startsAtUtc, DateTime endsAtUtc) =>
        endsAtUtc > startsAtUtc ? LocalDay(endsAtUtc.AddTicks(-1)) : LocalDay(startsAtUtc);

    /// <summary>Trả về ngày đầu tiên có tổng giờ ca vượt 8 giờ; chỉ xét các ngày lịch mà danh sách ca chạm tới.</summary>
    public static (DateOnly Day, TimeSpan Total)? CheckDailyMaximum(IEnumerable<Interval> shifts, IEnumerable<DateOnly>? onlyDays = null)
    {
        var all = shifts as Interval[] ?? shifts.ToArray();
        var days = (onlyDays ?? all.SelectMany(s => DaysCovered(s.StartsAtUtc, s.EndsAtUtc))).Distinct().OrderBy(d => d);
        foreach (var day in days)
        {
            var total = DailyTotal(all, day);
            if (total > MaximumDailyDuration) return (day, total);
        }
        return null;
    }

    public static TimeSpan DailyTotal(IEnumerable<Interval> shifts, DateOnly day)
    {
        var dayStart = UtcStartOfLocalDay(day);
        var dayEnd = UtcStartOfLocalDay(day.AddDays(1));
        var total = TimeSpan.Zero;
        foreach (var s in shifts) total += OverlapDuration(s.StartsAtUtc, s.EndsAtUtc, dayStart, dayEnd);
        return total;
    }

    public static IEnumerable<DateOnly> DaysCovered(DateTime startsAtUtc, DateTime endsAtUtc)
    {
        var last = InclusiveEndLocalDay(startsAtUtc, endsAtUtc);
        for (var d = LocalDay(startsAtUtc); d <= last; d = d.AddDays(1)) yield return d;
    }

    public static TimeSpan OverlapDuration(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd)
    {
        var start = aStart > bStart ? aStart : bStart;
        var end = aEnd < bEnd ? aEnd : bEnd;
        return end > start ? end - start : TimeSpan.Zero;
    }

    public static (DateOnly WeekStart, TimeSpan Total)? CheckWeeklyMaximum(
        IEnumerable<Interval> allOfficerShifts,
        IEnumerable<DateOnly> affectedWeeks)
    {
        var shifts = allOfficerShifts.ToArray();
        foreach (var weekStart in affectedWeeks.Distinct().OrderBy(x => x))
        {
            var wStartUtc = UtcStartOfLocalDay(weekStart);
            var wEndUtc = UtcStartOfLocalDay(weekStart.AddDays(7));
            var total = TimeSpan.Zero;
            foreach (var s in shifts) total += OverlapDuration(s.StartsAtUtc, s.EndsAtUtc, wStartUtc, wEndUtc);
            if (total > MaximumWeeklyDuration) return (weekStart, total);
        }
        return null;
    }

    public static DateOnly[] CoveredWeeks(DateTime startsAtUtc, DateTime endsAtUtc)
    {
        var first = WeekStart(LocalDay(startsAtUtc));
        var last = WeekStart(InclusiveEndLocalDay(startsAtUtc, endsAtUtc));
        var weeks = new List<DateOnly>();
        for (var w = first; w <= last; w = w.AddDays(7)) weeks.Add(w);
        return weeks.ToArray();
    }

    public static DateOnly? FindMissingScheduleDay(
        DateTime startsAtUtc,
        DateTime endsAtUtc,
        IEnumerable<Interval> activeShifts)
    {
        if (endsAtUtc <= startsAtUtc) return null;
        var shifts = activeShifts as Interval[] ?? activeShifts.ToArray();
        var firstDay = LocalDay(startsAtUtc);
        var lastDay = InclusiveEndLocalDay(startsAtUtc, endsAtUtc);
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            var dayStart = UtcStartOfLocalDay(day);
            var dayEnd = UtcStartOfLocalDay(day.AddDays(1));
            var sliceStart = startsAtUtc > dayStart ? startsAtUtc : dayStart;
            var sliceEnd = endsAtUtc < dayEnd ? endsAtUtc : dayEnd;
            if (!shifts.Any(s => s.StartsAtUtc < sliceEnd && s.EndsAtUtc > sliceStart))
                return day;
        }
        return null;
    }
}
