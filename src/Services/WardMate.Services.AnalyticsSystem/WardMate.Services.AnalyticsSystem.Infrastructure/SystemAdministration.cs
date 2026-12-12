using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using WardMate.RuntimeSettings;
using WardMate.Services.AnalyticsSystem.Application;
using WardMate.Services.AnalyticsSystem.Domain;

namespace WardMate.Services.AnalyticsSystem.Infrastructure;

// SYS-SETTINGS-01: IT_ADMIN sửa mọi con số trong SettingCatalog; mỗi lần sửa/khôi phục ghi nhật ký (ai, cũ, mới, lý do).
public sealed class SystemAdministration(AnalyticsDbContext db, IConfiguration config, TimeProvider clock) : ISystemAdministration
{
    public const string LookbackKey = SettingKeys.AnalyticsLookbackDays;
    private bool Enabled => config.GetValue("SystemAdministration:Enabled", false);
    private void EnsureEnabled()
    {
        if (!Enabled)
            throw new AnalyticsException(503, "system.administration_disabled", "Quản trị hệ thống chưa bật. Áp dụng migration trước khi bật SystemAdministration:Enabled.");
    }
    private SettingDefinition Definition(string key)
    {
        EnsureEnabled();
        return SettingCatalog.Find(key) ?? throw new AnalyticsException(404, "system.setting_not_found", "Khóa cấu hình không được hỗ trợ.");
    }
    // Khi chưa đặt: AnalyticsSystem biết cấu hình cũ của chính nó; dịch vụ khác hiển thị mặc định của danh mục.
    private int Unset(SettingDefinition d) => d.Service == "ANALYTICS_SYSTEM" ? Math.Clamp(RuntimeSettingsStore.Fallback(d, config), d.Min, d.Max) : d.Default;

    public async Task<SystemSettingDto[]> Settings(CancellationToken ct)
    {
        EnsureEnabled();
        var rows = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, ct);
        return SettingCatalog.All.Select(d => Map(d, rows.GetValueOrDefault(d.Key))).ToArray();
    }
    public async Task<SystemSettingDto> Setting(string key, CancellationToken ct)
    {
        var d = Definition(key);
        return Map(d, await db.SystemSettings.AsNoTracking().SingleOrDefaultAsync(x => x.Key == key, ct));
    }
    public async Task<SystemSettingDto> Update(string key, UpdateSystemSetting request, AuditActor actor, CancellationToken ct)
    {
        var d = Definition(key);
        Check(request.ExpectedVersion, request.Reason, actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serializes the first insert too; optimistic version still rejects stale client writes.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(343434, 1)", ct);
        var rows = await db.SystemSettings.ToDictionaryAsync(x => x.Key, ct);
        if (SettingCatalog.Validate(key, request.Value, k => rows.TryGetValue(k, out var r) ? r.Value : Unset(SettingCatalog.Find(k)!)) is { } error)
            throw new AnalyticsException(400, "system.invalid_setting", error);
        var s = rows.GetValueOrDefault(key);
        if ((s?.Version ?? 0) != request.ExpectedVersion)
            throw new AnalyticsException(409, "system.setting_conflict", "Cấu hình đã thay đổi. Đọc lại phiên bản trước khi lưu.");
        var previous = s?.Value ?? Unset(d);
        if (s is null) { s = new() { Key = key }; db.SystemSettings.Add(s); }
        s.Value = request.Value;
        s.Version = checked(s.Version + 1);
        s.UpdatedBy = actor.UserId;
        s.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        AddAudit(actor, "system.setting.updated", key, previous, s.Value, s.Version, request.Reason, s.UpdatedAtUtc);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Map(d, s);
    }
    // Xóa giá trị IT_ADMIN đã đặt: dịch vụ quay về cấu hình cũ/mặc định. Lần sửa sau dùng ExpectedVersion = 0.
    public async Task<SystemSettingDto> Reset(string key, ResetSystemSetting request, AuditActor actor, CancellationToken ct)
    {
        var d = Definition(key);
        Check(request.ExpectedVersion, request.Reason, actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(343434, 1)", ct);
        var rows = await db.SystemSettings.ToDictionaryAsync(x => x.Key, ct);
        var s = rows.GetValueOrDefault(key);
        if ((s?.Version ?? 0) != request.ExpectedVersion)
            throw new AnalyticsException(409, "system.setting_conflict", "Cấu hình đã thay đổi. Đọc lại phiên bản trước khi lưu.");
        if (s is null) return Map(d, null);
        var restored = Unset(d);
        if (SettingCatalog.Validate(key, restored, k => k == key ? restored : rows.TryGetValue(k, out var r) ? r.Value : Unset(SettingCatalog.Find(k)!)) is { } error)
            throw new AnalyticsException(400, "system.invalid_setting", "Không khôi phục được mặc định: " + error);
        db.SystemSettings.Remove(s);
        AddAudit(actor, "system.setting.reset", key, s.Value, restored, checked(s.Version + 1), request.Reason, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Map(d, null);
    }
    public async Task<IReadOnlyDictionary<string, int>> OverriddenValues(CancellationToken ct)
    {
        if (!Enabled) return new Dictionary<string, int>();
        var rows = await db.SystemSettings.AsNoTracking().Select(x => new { x.Key, x.Value }).ToArrayAsync(ct);
        return rows.Where(x => SettingCatalog.Find(x.Key) is not null).ToDictionary(x => x.Key, x => x.Value);
    }
    private static void Check(long expectedVersion, string? reason, AuditActor actor)
    {
        if (expectedVersion < 0 || string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 3 or > 500 || actor.UserId == Guid.Empty)
            throw new AnalyticsException(400, "system.invalid_setting", "Phiên bản không âm và lý do từ 3–500 ký tự.");
    }
    private void AddAudit(AuditActor actor, string action, string key, int previous, int value, long version, string reason, DateTime at) =>
        db.SystemAudits.Add(new SystemAuditLog { Id = Guid.NewGuid(), ActorId = actor.UserId, Action = action, EntityKey = key,
            PreviousValue = previous, NewValue = value, Version = version, Reason = reason.Trim(), ClientIp = actor.ClientIp,
            TraceId = actor.TraceId, OccurredAtUtc = at });
    private SystemSettingDto Map(SettingDefinition d, SystemSetting? s) => new(d.Key, s?.Value ?? Unset(d), s?.Version ?? 0,
        s?.UpdatedBy, s?.UpdatedAtUtc, d.Group, d.Service, d.Label, d.Unit, d.Min, d.Max, d.Default, d.Description, s is null);
    public async Task<AnalyticsPage<SystemAuditDto>> Audits(DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct)
    {
        EnsureEnabled();
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100 || from > to ||
            from is { Kind: not DateTimeKind.Utc } || to is { Kind: not DateTimeKind.Utc })
            throw new AnalyticsException(400, "system.invalid_query", "Dùng ngày UTC có Z, from ≤ to, page 1–100000 và pageSize 1–100.");
        var q = db.SystemAudits.AsNoTracking().AsQueryable();
        if (from.HasValue) q = q.Where(x => x.OccurredAtUtc >= from);
        if (to.HasValue) q = q.Where(x => x.OccurredAtUtc <= to);
        var count = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        return new(rows.Select(Map).ToArray(), page, pageSize, count);
    }
    public async Task<SystemAuditDto> Audit(Guid id, CancellationToken ct)
    {
        EnsureEnabled();
        return Map(await db.SystemAudits.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AnalyticsException(404, "system.audit_not_found", "Không tìm thấy nhật ký."));
    }
    private static SystemAuditDto Map(SystemAuditLog a) => new(a.Id, a.ActorId, a.Action, a.EntityKey, a.PreviousValue,
        a.NewValue, a.Version, a.Reason, a.ClientIp, a.TraceId, a.OccurredAtUtc);
}
