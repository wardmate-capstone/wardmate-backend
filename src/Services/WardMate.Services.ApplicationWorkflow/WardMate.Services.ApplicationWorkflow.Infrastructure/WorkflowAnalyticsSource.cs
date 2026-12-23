using System.Data;
using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

public sealed class WorkflowAnalyticsSource(WorkflowDbContext db, TimeProvider clock) : IWorkflowAnalyticsSource
{
    public async Task<WardApplicationCounts> WardCounts(string wardCode, CancellationToken ct)
    {
        var counts = await db.Applications.AsNoTracking()
            .Where(a => a.WardCode == wardCode && (a.Status == ApplicationStates.DocumentsReady || DeadlineOutcomes.OpenStatuses.Contains(a.Status)))
            .GroupBy(a => a.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToArrayAsync(ct);
        return new(counts.Where(x => x.Status != ApplicationStates.DocumentsReady).Sum(x => x.Count),
            counts.Where(x => x.Status == ApplicationStates.DocumentsReady).Sum(x => x.Count));
    }

    public Task<NotificationEmailContext?> ReadEmailContext(Guid applicationId, Guid eventId, CancellationToken ct) =>
        (from h in db.StatusHistory.AsNoTracking()
         join a in db.Applications.AsNoTracking() on h.ApplicationId equals a.Id
         where a.Id == applicationId && h.Id == eventId
         select new NotificationEmailContext(a.UserId, a.ApplicationCode ?? a.Id.ToString(), a.ProcedureTitle,
             h.ToStatus, h.Reason, h.ToStatus == "OFFICIALLY_RECEIVED" ? a.ReceiptNumber : null,
             h.ToStatus == "OFFICIALLY_RECEIVED" ? a.AppointmentDate : null, h.CreatedAt)).SingleOrDefaultAsync(ct);

    public async Task<DeadlineFacts> ReadDeadlines(string ward, DateOnly from, DateOnly to, Guid? procedureId, CancellationToken ct)
    {
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).UtcDateTime;
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).UtcDateTime;
        var asOf = clock.GetUtcNow().UtcDateTime;
        // Completed cohort uses readiness date; open backlog is a separate current snapshot, not a sum across days.
        var rows = await db.Applications.AsNoTracking().Where(a => a.WardCode == ward && (procedureId == null || a.ProcedureId == procedureId)
            && ((a.DocumentsReadyAt >= start && a.DocumentsReadyAt < end)
                || (a.DocumentsReadyAt == null && (a.Status == "SUBMITTED" || a.Status == "UNDER_REVIEW" || a.Status == "NEED_REVISION"))))
            .Select(a => new DeadlineFact(a.Id, a.Status, a.FirstSubmittedAtUtc, a.DueAtUtc, a.DocumentsReadyAt, a.DeadlineStatus, a.DeadlinePausedAtUtc, a.ProcedureId, a.AssignedOfficerId))
            .Take(100001).ToArrayAsync(ct);
        if (rows.Length > 100000) throw new InvalidOperationException("analytics.daily_source_limit");
        // ANA-11: tên mới nhất của mọi thủ tục từng có hồ sơ ở phường (kể cả thủ tục đã ẩn), để thống kê không hiện GUID.
        var names = await db.Applications.AsNoTracking().Where(a => a.WardCode == ward && (procedureId == null || a.ProcedureId == procedureId))
            .GroupBy(a => a.ProcedureId)
            .Select(g => new ProcedureName(g.Key, g.OrderByDescending(a => a.CreatedAt).Select(a => a.ProcedureTitle).First()))
            .Take(5000).ToArrayAsync(ct);
        return new(1, asOf, rows, names);
    }
    public async Task<AnalyticsDay> ReadDay(DateOnly date, CancellationToken ct)
    {
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).UtcDateTime;
        var end = start.AddDays(1);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // Use history, not SubmittedAt: SubmittedAt is overwritten on each resubmission.
        var rows = await (from h in db.StatusHistory.AsNoTracking()
            join a in db.Applications.AsNoTracking() on h.ApplicationId equals a.Id
            where h.CreatedAt >= start && h.CreatedAt < end && h.FromStatus != h.ToStatus
            select new { h.ApplicationId, h.FromStatus, h.ToStatus, h.ChangedBy, h.CreatedAt,
                a.ProcedureId, Ward = a.WardCode ?? "",
                FirstSubmitted = a.History.Where(x => x.ToStatus == "SUBMITTED")
                    .Select(x => (DateTime?)x.CreatedAt).Min() })
            .Take(100001).ToArrayAsync(ct);
        if (rows.Length > 100000) throw new InvalidOperationException("analytics.daily_source_limit");
        var procedures = rows.GroupBy(x => new { x.ProcedureId, x.Ward }).Select(g => new ProcedureDay(
            g.Key.ProcedureId, g.Key.Ward,
            g.Where(x => x.ToStatus == "SUBMITTED" && x.FromStatus == "DRAFT").Select(x => x.ApplicationId).Distinct().Count(),
            g.Where(x => x.ToStatus == "DOCUMENTS_READY").Select(x => x.ApplicationId).Distinct().Count(),
            g.Count(x => x.ToStatus == "NEED_REVISION"),
            g.Count(x => x.ToStatus == "SUBMITTED" && x.FromStatus == "NEED_REVISION"),
            g.Where(x => x.ToStatus == "CANCELLED").Select(x => x.ApplicationId).Distinct().Count(),
            g.Where(x => x.ToStatus == "APPROVED").Select(x => x.ApplicationId).Distinct().Count(),
            g.Where(x => x.ToStatus == "REJECTED").Select(x => x.ApplicationId).Distinct().Count(),
            // ANA-10: hồ sơ được tiếp nhận tại quầy trong ngày (đếm theo hồ sơ).
            g.Where(x => x.ToStatus == "OFFICIALLY_RECEIVED").Select(x => x.ApplicationId).Distinct().Count())).ToArray();
        var officers = rows.Where(x => x.ChangedBy != Guid.Empty && x.ToStatus is "DOCUMENTS_READY" or "NEED_REVISION")
            .GroupBy(x => new { x.ChangedBy, x.ProcedureId, x.Ward }).Select(g =>
            {
                var samples = g.Where(x => x.ToStatus == "DOCUMENTS_READY" && x.FirstSubmitted.HasValue && x.CreatedAt >= x.FirstSubmitted)
                    .GroupBy(x => x.ApplicationId).Select(x => x.OrderBy(y => y.CreatedAt).First()).ToArray();
                return new OfficerDay(g.Key.ChangedBy, g.Key.ProcedureId, g.Key.Ward,
                    g.Where(x => x.ToStatus == "DOCUMENTS_READY").Select(x => x.ApplicationId).Distinct().Count(),
                    g.Count(x => x.ToStatus == "NEED_REVISION"), samples.Length,
                    samples.Sum(x => (x.CreatedAt - x.FirstSubmitted!.Value).TotalMinutes));
            }).ToArray();
        await tx.CommitAsync(ct);
        return new(1, date, clock.GetUtcNow().UtcDateTime, "Asia/Ho_Chi_Minh", procedures, officers);
    }
}
