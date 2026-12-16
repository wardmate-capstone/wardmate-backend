using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

public sealed class DispatchService(WorkflowDbContext db, IDispatchDirectory directory, IProcedureCatalogClient catalog, TimeProvider clock, Microsoft.Extensions.Options.IOptions<StaffingOptions> staffingOptions) : IDispatchService
{
    private bool SkipShiftCheck => staffingOptions.Value.SkipShiftCheck;
    private static bool Manager(ReviewActor a) => a.IsManager && !string.IsNullOrWhiteSpace(a.WardCode);
    private static WorkflowResult<T> Fail<T>(int status, string code, string message) => WorkflowResult<T>.Fail(status, "dispatch." + code, message);
    private IQueryable<ApplicationRecord> Scope(ReviewActor actor) => InScope(db.Applications, actor);
    /// <summary>DISPATCH-DRAFT-01: Manager chỉ thấy hồ sơ cùng phường đã gửi; bản nháp của công dân không thuộc phạm vi điều phối.</summary>
    public static IQueryable<ApplicationRecord> InScope(IQueryable<ApplicationRecord> source, ReviewActor actor) =>
        source.Where(x => x.WardCode == actor.WardCode && x.UserId != actor.Id && x.Status != ApplicationStates.Draft);
    public const string SortAsc = "createdAt_asc", SortDesc = "createdAt_desc";
    private static readonly string[] Statuses = ["SUBMITTED", "UNDER_REVIEW", "NEED_REVISION", "DOCUMENTS_READY", "OFFICIALLY_RECEIVED", "APPROVED", "CANCELLED", "REJECTED"];

    /// <summary>
    /// DISPATCH-SEARCH-01: tách từ khóa thành các từ (tối đa 10), escape ký tự đại diện của LIKE (\ % _) để tìm đúng chữ.
    /// Bỏ dấu và hoa/thường do PostgreSQL (unaccent + ILIKE) xử lý.
    /// </summary>
    public static string[] SearchPatterns(string? search) => (search ?? "")
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(10)
        .Select(w => "%" + w.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%").ToArray();

    public static string? InvalidQuery(DispatchListQuery query)
    {
        if (query.Search is { } s && s.Trim().Length > 200) return "search tối đa 200 ký tự.";
        if (query.Sort is { } sort && sort.Trim() is not (SortAsc or SortDesc)) return "sort phải là createdAt_asc hoặc createdAt_desc.";
        if (query.Status is { } st && !string.IsNullOrWhiteSpace(st) && !Statuses.Contains(st.Trim().ToUpperInvariant())) return "status không hợp lệ.";
        return null;
    }

    public async Task<WorkflowResult<object>> List(ReviewActor actor, DispatchListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = (query.Page, query.PageSize);
        if (!Manager(actor)) return Fail<object>(403, "forbidden", "Cần Manager có phường quản lý.");
        if (page < 1 || page > 1000000 || pageSize is < 1 or > 100) return Fail<object>(400, "invalid_page", "Trang không hợp lệ; pageSize từ 1 đến 100.");
        if (InvalidQuery(query) is { } invalid) return Fail<object>(400, "invalid_query", invalid);
        var q = Scope(actor).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Status)) { var status = query.Status.Trim().ToUpperInvariant(); q = q.Where(x => x.Status == status); }
        foreach (var pattern in SearchPatterns(query.Search))
            q = q.Where(x => EF.Functions.ILike(
                WorkflowDbContext.Unaccent(x.ApplicationCode + " " + x.ProcedureTitle + " " + (x.AssignedOfficerName ?? "")),
                WorkflowDbContext.Unaccent(pattern), "\\"));
        var total = await q.CountAsync(ct);
        var ordered = query.Sort?.Trim() == SortDesc
            ? q.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            : q.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id);
        var items = await ordered.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new DispatchApplication(x.Id, x.ApplicationCode, x.ProcedureId, x.ProcedureTitle, x.Status, x.AssignedOfficerId, x.AssignedOfficerId == null ? null : x.AssignedOfficerName, x.AssignmentVersion, x.CategoryId)).ToArrayAsync(ct);
        return WorkflowResult<object>.Ok(new { items, page, pageSize, total });
    }
    private async Task<int?> Category(ApplicationRecord a, CancellationToken ct)
    {
        if (a.CategoryId is > 0) return a.CategoryId;
        var result = await catalog.Get(a.ProcedureId, ct);
        return result.Error is null && result.Value?.CategoryId is > 0 ? result.Value.CategoryId : null;
    }
    internal static string[] Reasons(ApplicationRecord app, DispatchOfficer officer, int category, string permission = "workflow.assign") =>
        new[] { !officer.IsActive ? "ACCOUNT_INACTIVE" : null, officer.WardCode != app.WardCode ? "WARD_MISMATCH" : null,
            !officer.Roles.Contains("FRONT_DESK_OFFICER") || officer.Roles.Contains("MANAGER") ? "ROLE_MISMATCH" : null,
            !officer.AssignedCategories.Contains(category) ? "CATEGORY_MISMATCH" : null,
            officer.Permissions?.Contains(permission) != true ? (permission == "workflow.assign" ? "ASSIGN_PERMISSION_MISSING" : "RESPOND_PERMISSION_MISSING") : null,
            officer.Id == app.UserId ? "APPLICATION_OWNER" : null }.OfType<string>().ToArray();
    public async Task<WorkflowResult<DispatchCandidate[]>> Candidates(ReviewActor actor, Guid id, string token, CancellationToken ct)
    {
        if (!Manager(actor)) return Fail<DispatchCandidate[]>(403, "forbidden", "Cần Manager có phường quản lý.");
        var a = await Scope(actor).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Fail<DispatchCandidate[]>(404, "not_found", "Không tìm thấy hồ sơ trong phạm vi.");
        var category = await Category(a, ct);
        if (category is null) return Fail<DispatchCandidate[]>(503, "category_unavailable", "Chưa xác định được lĩnh vực hồ sơ từ Catalog.");
        var officers = await directory.Officers(token, ct);
        var counts = await db.Applications.Where(x => x.WardCode == actor.WardCode && x.AssignedOfficerId != null &&
            (x.Status == "SUBMITTED" || x.Status == "UNDER_REVIEW" || x.Status == "NEED_REVISION" || x.Status == "DOCUMENTS_READY"))
            .GroupBy(x => x.AssignedOfficerId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var candidates = new List<DispatchCandidate>();
        foreach (var officer in officers)
        {
            var reasons = Reasons(a, officer, category.Value).Concat(await StaffingLocks.Availability(db, officer.Id, a.WardCode, clock.GetUtcNow().UtcDateTime, ct, SkipShiftCheck)).ToArray();
            candidates.Add(new(officer.Id, officer.FullName, reasons.Length == 0, counts.GetValueOrDefault(officer.Id), reasons));
        }
        return WorkflowResult<DispatchCandidate[]>.Ok(candidates.OrderByDescending(x => x.Eligible).ThenBy(x => x.ActiveApplicationCount).ThenBy(x => x.OfficerId).ToArray());
    }
    public async Task<WorkflowResult<AssignmentRecord>> Assign(ReviewActor actor, Guid id, DispatchAssignmentInput input, string token, CancellationToken ct)
    {
        if (!Manager(actor)) return Fail<AssignmentRecord>(403, "forbidden", "Cần Manager có phường quản lý.");
        if (input.OfficerId == Guid.Empty || input.ExpectedAssignmentVersion < 0 || string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 2000)
            return Fail<AssignmentRecord>(400, "invalid_input", "Cần cán bộ, revision và lý do hợp lệ tối đa 2000 ký tự.");
        // Fetch authoritative IAM data for each write; never trust candidate data supplied by FE.
        var officers = await directory.Officers(token, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await StaffingLocks.Ward(db, actor.WardCode!, ct);
        var a = await db.Applications.FromSqlInterpolated($"SELECT * FROM applications WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (a is null || a.WardCode != actor.WardCode || a.UserId == actor.Id) return Fail<AssignmentRecord>(404, "not_found", "Không tìm thấy hồ sơ trong phạm vi.");
        if (a.AssignmentVersion != input.ExpectedAssignmentVersion) return Fail<AssignmentRecord>(409, "version_conflict", "Phân công đã thay đổi. Tải lại hồ sơ.");
        if (a.Status is not ("SUBMITTED" or "UNDER_REVIEW" or "NEED_REVISION" or "DOCUMENTS_READY"))
            return Fail<AssignmentRecord>(409, "invalid_status", "Trạng thái hồ sơ không cho phép phân công.");
        if (!await db.Versions.AnyAsync(x => x.ApplicationId == id, ct)) return Fail<AssignmentRecord>(409, "snapshot_missing", "Hồ sơ chưa có phiên bản đã nộp.");
        if (a.AssignedOfficerId == input.OfficerId) return Fail<AssignmentRecord>(409, "already_assigned", "Cán bộ đã phụ trách hồ sơ này.");
        var category = await Category(a, ct);
        if (category is null) return Fail<AssignmentRecord>(503, "category_unavailable", "Chưa xác minh được lĩnh vực hồ sơ.");
        var officer = officers.SingleOrDefault(x => x.Id == input.OfficerId);
        if (officer is null || Reasons(a, officer, category.Value).Length > 0)
            return Fail<AssignmentRecord>(422, "officer_ineligible", "Cán bộ phải đang hoạt động, đúng phường, vai trò và lĩnh vực, không phải chủ hồ sơ.");
        if ((await StaffingLocks.Availability(db, officer.Id, a.WardCode, clock.GetUtcNow().UtcDateTime, ct, SkipShiftCheck)).Length > 0)
            return Fail<AssignmentRecord>(422, "officer_unavailable", "Cán bộ cần có ca làm hiện tại và không trong thời gian nghỉ đã duyệt.");

        var now = clock.GetUtcNow().UtcDateTime;
        var initial = a.Status == ApplicationStates.Submitted && a.AssignedOfficerId is null;
        if (initial)
        {
            db.StatusHistory.Add(new ApplicationStatusHistory { ApplicationId = a.Id, FromStatus = a.Status, ToStatus = ApplicationStates.UnderReview, ChangedBy = actor.Id, CreatedAt = now });
            a.Status = ApplicationStates.UnderReview;
        }
        var h = RecordAssignment(db, a, initial ? "ASSIGN" : "TRANSFER", actor, officer, input.Reason, now);
        a.CategoryId = category;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);

        var record = new AssignmentRecord
        {
            Id = h.Id,
            ApplicationId = a.Id,
            FromOfficerId = h.FromOfficerId,
            ToOfficerId = h.ToOfficerId ?? officer.Id,
            ActorId = actor.Id,
            FromOfficerName = h.FromOfficerName,
            ToOfficerName = h.ToOfficerName,
            ActorName = h.ActorName,
            Version = a.AssignmentVersion,
            Reason = input.Reason.Trim(),
            CreatedAt = h.CreatedAt,
            Action = h.Action
        };
        return WorkflowResult<AssignmentRecord>.Ok(record);
    }
    // WF-ASSIGN-STRANDED-01: trạng thái còn cán bộ phụ trách; gỡ hàng loạt chỉ cho 3 trạng thái đầu, DOCUMENTS_READY phải chuyển cho người khác.
    private static readonly string[] HeldStatuses = [ApplicationStates.Submitted, ApplicationStates.UnderReview, ApplicationStates.NeedRevision, ApplicationStates.DocumentsReady];
    public const int MaxStrandedRelease = 50;

    /// <summary>
    /// WF-ASSIGN-STRANDED-01: lý do cán bộ đang phụ trách không còn xử lý được hồ sơ của phường. Không xét ca làm:
    /// ngoài ca vẫn được xử lý hồ sơ đã nhận (WF-CLAIM-SHIFT-01). officer null = không còn trong danh sách cán bộ của phường.
    /// </summary>
    public static string[] StrandedReasons(DispatchOfficer? officer, string ward, int? category, bool onLeave) =>
        new[] { officer is null ? "NOT_IN_WARD" : null,
            officer is { IsActive: false } ? "ACCOUNT_INACTIVE" : null,
            officer is not null && officer.WardCode != ward ? "WARD_MISMATCH" : null,
            officer is not null && !officer.Roles.Contains("FRONT_DESK_OFFICER") ? "ROLE_MISMATCH" : null,
            officer is not null && category is > 0 && !officer.AssignedCategories.Contains(category.Value) ? "CATEGORY_MISMATCH" : null,
            onLeave ? "APPROVED_LEAVE" : null }.OfType<string>().ToArray();

    private async Task<HashSet<Guid>> OnLeave(string ward, Guid[] officers, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return (await db.Leaves.AsNoTracking().Where(x => officers.Contains(x.OfficerId) && x.WardCode == ward && x.Status == "APPROVED" && x.StartsAtUtc <= now && x.EndsAtUtc > now)
            .Select(x => x.OfficerId).Distinct().ToArrayAsync(ct)).ToHashSet();
    }

    public async Task<WorkflowResult<StrandedApplication[]>> Stranded(ReviewActor actor, string token, CancellationToken ct)
    {
        if (!Manager(actor)) return Fail<StrandedApplication[]>(403, "forbidden", "Cần Manager có phường quản lý.");
        var held = await Scope(actor).AsNoTracking().Where(x => x.AssignedOfficerId != null && HeldStatuses.Contains(x.Status))
            .Select(x => new { x.Id, x.ApplicationCode, x.ProcedureTitle, x.Status, Officer = x.AssignedOfficerId!.Value, x.AssignedOfficerName, x.AssignmentVersion, x.DueAtUtc, x.CategoryId })
            .ToArrayAsync(ct);
        if (held.Length == 0) return WorkflowResult<StrandedApplication[]>.Ok([]);
        var officers = (await directory.Officers(token, ct)).ToDictionary(x => x.Id);
        var leave = await OnLeave(actor.WardCode!, held.Select(x => x.Officer).Distinct().ToArray(), ct);
        return WorkflowResult<StrandedApplication[]>.Ok(held
            .Select(x => new StrandedApplication(x.Id, x.ApplicationCode, x.ProcedureTitle, x.Status, x.Officer, x.AssignedOfficerName, x.AssignmentVersion, x.DueAtUtc,
                StrandedReasons(officers.GetValueOrDefault(x.Officer), actor.WardCode!, x.CategoryId, leave.Contains(x.Officer))))
            .Where(x => x.Reasons.Length > 0)
            .OrderBy(x => x.DueAtUtc == null).ThenBy(x => x.DueAtUtc).ThenBy(x => x.Id).ToArray());
    }

    public async Task<WorkflowResult<StrandedReleaseResult>> ReleaseStranded(ReviewActor actor, StrandedReleaseInput input, string token, CancellationToken ct)
    {
        if (!Manager(actor)) return Fail<StrandedReleaseResult>(403, "forbidden", "Cần Manager có phường quản lý.");
        var ids = (input.ApplicationIds ?? []).Where(x => x != Guid.Empty).Distinct().ToArray();
        if (ids.Length is 0 or > MaxStrandedRelease || !AssignmentHandlers.ValidReason(input.Reason))
            return Fail<StrandedReleaseResult>(400, "invalid_input", $"Cần 1–{MaxStrandedRelease} hồ sơ và lý do 5–500 ký tự.");
        // Kiểm lại phía server với dữ liệu IAM mới nhất; không tin danh sách FE gửi lên.
        var officers = (await directory.Officers(token, ct)).ToDictionary(x => x.Id);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await StaffingLocks.Ward(db, actor.WardCode!, ct);
        var apps = new Dictionary<Guid, ApplicationRecord>();
        foreach (var id in ids.Order())
        {
            var app = db.Database.IsRelational()
                ? await db.Applications.FromSqlInterpolated($"SELECT * FROM applications WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
                : await db.Applications.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (app is not null && app.WardCode == actor.WardCode && app.UserId != actor.Id && app.Status != ApplicationStates.Draft) apps[id] = app;
        }
        var leave = await OnLeave(actor.WardCode!, apps.Values.Where(x => x.AssignedOfficerId != null).Select(x => x.AssignedOfficerId!.Value).Distinct().ToArray(), ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var reason = input.Reason!.Trim();
        var items = new List<StrandedReleaseItem>();
        foreach (var id in ids)
        {
            if (!apps.TryGetValue(id, out var a)) { items.Add(new(id, false, "NOT_FOUND", null, null)); continue; }
            string? skipped = a.AssignedOfficerId is not { } officer ? "NOT_ASSIGNED"
                : a.Status == ApplicationStates.DocumentsReady ? "USE_TRANSFER"
                : !HeldStatuses.Contains(a.Status) ? "INVALID_STATUS"
                : StrandedReasons(officers.GetValueOrDefault(officer), actor.WardCode!, a.CategoryId, leave.Contains(officer)).Length == 0 ? "OFFICER_AVAILABLE"
                : null;
            if (skipped is not null) { items.Add(new(id, false, skipped, a.Status, a.AssignmentVersion)); continue; }
            if (a.Status == ApplicationStates.UnderReview)
            {
                db.StatusHistory.Add(new ApplicationStatusHistory { ApplicationId = a.Id, FromStatus = a.Status, ToStatus = ApplicationStates.Submitted, ChangedBy = actor.Id, Reason = reason, CreatedAt = now });
                a.Status = ApplicationStates.Submitted;
            }
            AssignmentHandlers.Record(a, "RELEASE", actor.Id, actor.FullName, null, null, reason, now);
            db.AssignmentHistory.Add(a.AssignmentHistory.Last());
            items.Add(new(id, true, null, a.Status, a.AssignmentVersion));
        }
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return WorkflowResult<StrandedReleaseResult>.Ok(new(items.Count(x => x.Released), items.ToArray()));
    }

    internal static ApplicationAssignmentHistory RecordAssignment(WorkflowDbContext db, ApplicationRecord app, string action, ReviewActor actor, DispatchOfficer officer, string reason, DateTime now)
    {
        var text = reason.Trim();
        AssignmentHandlers.Record(app, action, actor.Id, actor.FullName, officer.Id, officer.FullName, text[..Math.Min(500, text.Length)], now);
        var history = app.AssignmentHistory.Last();
        db.AssignmentHistory.Add(history);
        return history;
    }

    public async Task<WorkflowResult<AssignmentRecord[]>> History(ReviewActor actor, Guid id, CancellationToken ct)
    {
        if (!Manager(actor)) return Fail<AssignmentRecord[]>(403, "forbidden", "Cần Manager có phường quản lý.");
        if (!await Scope(actor).AnyAsync(x => x.Id == id, ct)) return Fail<AssignmentRecord[]>(404, "not_found", "Không tìm thấy hồ sơ trong phạm vi.");
        var raw = await db.AssignmentHistory.AsNoTracking().Where(x => x.ApplicationId == id).OrderBy(x => x.CreatedAt).ToArrayAsync(ct);
        var records = new List<AssignmentRecord>();
        for (var i = 0; i < raw.Length; i++)
        {
            var h = raw[i];
            var reason = h.Reason ?? string.Empty;
            records.Add(new AssignmentRecord
            {
                Id = h.Id,
                ApplicationId = h.ApplicationId,
                FromOfficerId = h.FromOfficerId,
                ToOfficerId = h.ToOfficerId ?? Guid.Empty,
                ActorId = h.ActorId,
                FromOfficerName = h.FromOfficerName,
                ToOfficerName = h.ToOfficerName,
                ActorName = h.ActorName,
                Version = i + 1,
                Reason = reason,
                CreatedAt = h.CreatedAt,
                Action = h.Action
            });
        }
        return WorkflowResult<AssignmentRecord[]>.Ok(records.ToArray());
    }
}
