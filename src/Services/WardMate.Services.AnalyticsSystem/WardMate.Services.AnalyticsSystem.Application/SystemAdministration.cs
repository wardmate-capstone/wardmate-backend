using System.ComponentModel.DataAnnotations;

namespace WardMate.Services.AnalyticsSystem.Application;

// SYS-SETTINGS-01: giới hạn từng khóa nằm trong SettingCatalog; Range ở đây chỉ chặn số vô lý trước khi vào service.
public sealed record UpdateSystemSetting([param: Range(-1, 1_000_000)] int Value,
    [param: Range(0, long.MaxValue)] long ExpectedVersion,
    [param: Required, StringLength(500, MinimumLength = 3)] string Reason);
public sealed record ResetSystemSetting([param: Range(0, long.MaxValue)] long ExpectedVersion,
    [param: Required, StringLength(500, MinimumLength = 3)] string Reason);
// Trường mô tả thêm ở cuối để giữ tương thích với FE đang đọc Key/Value/Version.
public sealed record SystemSettingDto(string Key, int Value, long Version, Guid? UpdatedBy, DateTime? UpdatedAtUtc,
    string? Group = null, string? Service = null, string? Label = null, string? Unit = null, int? Min = null, int? Max = null,
    int? DefaultValue = null, string? Description = null, bool IsDefault = false);
public sealed record SystemAuditDto(Guid Id, Guid ActorId, string Action, string EntityKey, int? PreviousValue,
    int NewValue, long Version, string Reason, string? ClientIp, string TraceId, DateTime OccurredAtUtc);
public sealed record AuditActor(Guid UserId, string? ClientIp, string TraceId);
public interface ISystemAdministration
{
    Task<SystemSettingDto[]> Settings(CancellationToken ct);
    Task<SystemSettingDto> Setting(string key, CancellationToken ct);
    Task<SystemSettingDto> Update(string key, UpdateSystemSetting request, AuditActor actor, CancellationToken ct);
    Task<SystemSettingDto> Reset(string key, ResetSystemSetting request, AuditActor actor, CancellationToken ct);
    /// <summary>Giá trị IT_ADMIN đã đặt (chỉ các khóa trong danh mục) cho các service đọc định kỳ.</summary>
    Task<IReadOnlyDictionary<string, int>> OverriddenValues(CancellationToken ct);
    Task<AnalyticsPage<SystemAuditDto>> Audits(DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct);
    Task<SystemAuditDto> Audit(Guid id, CancellationToken ct);
}
