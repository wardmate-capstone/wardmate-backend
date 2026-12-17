using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

public static class LeaveStatisticsCalculator
{
    public sealed record ShiftSlice(Guid OfficerId, DateTime StartsAtUtc, DateTime EndsAtUtc);
    public sealed record LeaveSlice(Guid OfficerId, DateTime StartsAtUtc, DateTime EndsAtUtc);

    public static double CalculateDayLeaveWeight(
        DateOnly day,
        IEnumerable<ShiftSlice> officerShiftsOnDay,
        IEnumerable<(DateTime StartsAtUtc, DateTime EndsAtUtc)> leaveSegmentsInDay)
    {
        var segments = leaveSegmentsInDay.Where(x => x.EndsAtUtc > x.StartsAtUtc).ToArray();
        if (segments.Length == 0) return 0d;

        var dayStart = ShiftDurationRules.UtcStartOfLocalDay(day);
        var dayEnd = ShiftDurationRules.UtcStartOfLocalDay(day.AddDays(1));
        var shifts = officerShiftsOnDay
            .Where(s => s.EndsAtUtc > dayStart && s.StartsAtUtc < dayEnd)
            .OrderBy(s => s.StartsAtUtc)
            .ToArray();

        // WF-WS-11: ngày không có ca (lễ, cuối tuần, ngày chưa xếp ca) nằm trong khoảng nghỉ không tính vào số ngày nghỉ.
        // Ca đã bị hủy bởi đơn nghỉ đã duyệt vẫn được nơi gọi đưa vào danh sách, nên đơn đã duyệt không thành 0 ngày.
        if (shifts.Length == 0) return 0d;

        if (shifts.Length >= 2)
        {
            var covered = shifts.Count(s =>
                segments.Any(seg => seg.StartsAtUtc < s.EndsAtUtc && seg.EndsAtUtc > s.StartsAtUtc));
            if (covered == 0) return 0d;
            return covered < shifts.Length ? 0.5d : 1d;
        }

        return 1d;
    }

    public static double ComputeLeaveDays(
        DateTime periodStartUtc,
        DateTime periodEndUtc,
        IEnumerable<LeaveSlice> leaves,
        IReadOnlyCollection<ShiftSlice> relevantShifts)
    {
        var shiftsByOfficer = relevantShifts.ToLookup(s => s.OfficerId);
        var segmentsByOfficerDay = new Dictionary<(Guid OfficerId, DateOnly Day), List<(DateTime StartsAtUtc, DateTime EndsAtUtc)>>();

        foreach (var item in leaves)
        {
            var effStart = item.StartsAtUtc > periodStartUtc ? item.StartsAtUtc : periodStartUtc;
            var effEnd = item.EndsAtUtc < periodEndUtc ? item.EndsAtUtc : periodEndUtc;
            if (effEnd <= effStart) continue;

            var startDay = ShiftDurationRules.LocalDay(effStart);
            var endDay = ShiftDurationRules.InclusiveEndLocalDay(effStart, effEnd);
            for (var day = startDay; day <= endDay; day = day.AddDays(1))
            {
                var dStart = ShiftDurationRules.UtcStartOfLocalDay(day);
                var dEnd = ShiftDurationRules.UtcStartOfLocalDay(day.AddDays(1));
                var sliceStart = effStart > dStart ? effStart : dStart;
                var sliceEnd = effEnd < dEnd ? effEnd : dEnd;
                if (sliceEnd <= sliceStart) continue;

                var key = (item.OfficerId, day);
                if (!segmentsByOfficerDay.TryGetValue(key, out var list))
                {
                    list = [];
                    segmentsByOfficerDay[key] = list;
                }
                list.Add((sliceStart, sliceEnd));
            }
        }

        var total = 0d;
        foreach (var (key, segments) in segmentsByOfficerDay)
            total += CalculateDayLeaveWeight(key.Day, shiftsByOfficer[key.OfficerId], segments);
        return Math.Round(total, 2, MidpointRounding.AwayFromZero);
    }

    public static LeaveStatisticsView Compute(
        int year,
        int? month,
        string wardCode,
        IReadOnlyCollection<OfficerLeave> leaves,
        IReadOnlyDictionary<Guid, string?> officerNames,
        IReadOnlyCollection<Guid> baseOfficerIds,
        IReadOnlyCollection<ShiftSlice>? relevantShifts = null)
    {
        var shifts = relevantShifts ?? Array.Empty<ShiftSlice>();
        var localStart = month.HasValue ? new DateOnly(year, month.Value, 1) : new DateOnly(year, 1, 1);
        var localEnd = month.HasValue ? localStart.AddMonths(1) : localStart.AddYears(1);
        var periodStartUtc = ShiftDurationRules.UtcStartOfLocalDay(localStart);
        var periodEndUtc = ShiftDurationRules.UtcStartOfLocalDay(localEnd);

        var periodLeaves = leaves
            .Where(x => x.StartsAtUtc < periodEndUtc && x.EndsAtUtc > periodStartUtc)
            .ToArray();

        var allOfficerIds = baseOfficerIds
            .Concat(periodLeaves.Select(x => x.OfficerId))
            .Distinct()
            .ToArray();

        var byOfficer = allOfficerIds
            .Select(id =>
            {
                var summary = Aggregate(periodStartUtc, periodEndUtc, periodLeaves.Where(x => x.OfficerId == id), shifts);
                officerNames.TryGetValue(id, out var fullName);
                return new OfficerLeaveStatisticsItem(
                    id,
                    fullName,
                    summary.TotalRequests,
                    summary.ApprovedRequests,
                    summary.PendingRequests,
                    summary.RejectedRequests,
                    summary.CancelledRequests,
                    summary.ApprovedDays,
                    summary.ApprovedHours);
            })
            .OrderBy(x => x.FullName ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.OfficerId)
            .ToArray();

        var totals = Aggregate(periodStartUtc, periodEndUtc, periodLeaves, shifts);

        var monthlyBreakdown = month.HasValue
            ? Array.Empty<MonthlyLeaveStatisticsItem>()
            : Enumerable.Range(1, 12).Select(m =>
            {
                var mStartLocal = new DateOnly(year, m, 1);
                var mStartUtc = ShiftDurationRules.UtcStartOfLocalDay(mStartLocal);
                var mEndUtc = ShiftDurationRules.UtcStartOfLocalDay(mStartLocal.AddMonths(1));
                var mSummary = Aggregate(mStartUtc, mEndUtc, periodLeaves, shifts);
                return new MonthlyLeaveStatisticsItem(
                    m,
                    mSummary.TotalRequests,
                    mSummary.ApprovedRequests,
                    mSummary.PendingRequests,
                    mSummary.RejectedRequests,
                    mSummary.CancelledRequests,
                    mSummary.ApprovedDays,
                    mSummary.ApprovedHours);
            }).ToArray();

        return new LeaveStatisticsView(year, month, wardCode, totals, byOfficer, monthlyBreakdown);
    }

    private static LeaveSummaryCounts Aggregate(
        DateTime periodStartUtc,
        DateTime periodEndUtc,
        IEnumerable<OfficerLeave> source,
        IReadOnlyCollection<ShiftSlice> relevantShifts)
    {
        var items = source.Where(x => x.StartsAtUtc < periodEndUtc && x.EndsAtUtc > periodStartUtc).ToArray();
        var approved = 0;
        var pending = 0;
        var rejected = 0;
        var cancelled = 0;
        var totalHours = 0d;
        var approvedSlices = new List<LeaveSlice>();

        foreach (var item in items)
        {
            switch (item.Status)
            {
                case "APPROVED":
                    approved++;
                    var effStart = item.StartsAtUtc > periodStartUtc ? item.StartsAtUtc : periodStartUtc;
                    var effEnd = item.EndsAtUtc < periodEndUtc ? item.EndsAtUtc : periodEndUtc;
                    if (effEnd > effStart)
                    {
                        totalHours += (effEnd - effStart).TotalHours;
                        approvedSlices.Add(new LeaveSlice(item.OfficerId, effStart, effEnd));
                    }
                    break;
                case "PENDING":
                    pending++;
                    break;
                case "REJECTED":
                    rejected++;
                    break;
                case "CANCELLED":
                    cancelled++;
                    break;
            }
        }

        var approvedDays = ComputeLeaveDays(periodStartUtc, periodEndUtc, approvedSlices, relevantShifts);
        return new LeaveSummaryCounts(
            items.Length,
            approved,
            pending,
            rejected,
            cancelled,
            approvedDays,
            Math.Round(totalHours, 2, MidpointRounding.AwayFromZero));
    }
}
