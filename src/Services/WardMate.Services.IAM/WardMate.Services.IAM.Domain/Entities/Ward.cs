namespace WardMate.Services.IAM.Domain.Entities;

/// <summary>WARD-LIFECYCLE-01: phường ngừng hoạt động theo 2 bước, không xóa và không đổi mã.</summary>
public static class WardStatuses
{
    public const string Active = "ACTIVE";
    /// <summary>Không nhận hồ sơ mới; cán bộ vẫn xử lý hồ sơ đang có.</summary>
    public const string NotAccepting = "NOT_ACCEPTING";
    public const string Inactive = "INACTIVE";
    public static readonly string[] All = [Active, NotAccepting, Inactive];
}

public sealed class Ward
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = WardStatuses.Active;
    public DateTime? StatusChangedAtUtc { get; set; }
}
