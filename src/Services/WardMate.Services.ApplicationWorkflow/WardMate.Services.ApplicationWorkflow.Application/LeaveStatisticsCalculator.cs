using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

public static class LeaveStatisticsCalculator
{
    public static LeaveStatisticsView Compute(
        int year,
        int? month,
        string wardCode,
        IReadOnlyCollection<OfficerLeave> leaves,
        IReadOnlyDictionary<Guid, string?> officerNames,
        IReadOnlyCollection<Guid> baseOfficerIds)
    {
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
                var summary = Aggregate(periodStartUtc, periodEndUtc, periodLeaves.Where(x => x.OfficerId == id));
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

        var totals = Aggregate(periodStartUtc, periodEndUtc, periodLeaves);

        var monthlyBreakdown = month.HasValue
            ? Array.Empty<MonthlyLeaveStatisticsItem>()
            : Enumerable.Range(1, 12).Select(m =>
            {
                var mStartLocal = new DateOnly(year, m, 1);
                var mStartUtc = ShiftDurationRules.UtcStartOfLocalDay(mStartLocal);
                var mEndUtc = ShiftDurationRules.UtcStartOfLocalDay(mStartLocal.AddMonths(1));
                var mSummary = Aggregate(mStartUtc, mEndUtc, periodLeaves);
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

    private static LeaveSummaryCounts Aggregate(DateTime periodStartUtc, DateTime periodEndUtc, IEnumerable<OfficerLeave> source)
    {
        var items = source.Where(x => x.StartsAtUtc < periodEndUtc && x.EndsAtUtc > periodStartUtc).ToArray();
        var approved = 0;
        var pending = 0;
        var rejected = 0;
        var cancelled = 0;
        var totalHours = 0d;
        var officerDays = new HashSet<(Guid OfficerId, DateOnly Day)>();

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
                        var startDay = ShiftDurationRules.LocalDay(effStart);
                        var endDay = ShiftDurationRules.InclusiveEndLocalDay(effStart, effEnd);
                        for (var day = startDay; day <= endDay; day = day.AddDays(1))
                            officerDays.Add((item.OfficerId, day));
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

        return new LeaveSummaryCounts(
            items.Length,
            approved,
            pending,
            rejected,
            cancelled,
            officerDays.Count,
            Math.Round(totalHours, 2, MidpointRounding.AwayFromZero));
    }
}
