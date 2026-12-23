using WardMate.Services.IAM.Application.Common;

namespace WardMate.Services.IAM.Application.Accounts;

/// <summary>Số hồ sơ còn lại của phường, do ApplicationWorkflow đếm.</summary>
public sealed record WardApplicationCounts(int OpenApplicationCount, int DocumentsReadyCount);
/// <summary>Số liệu quyết định phường đã ngừng hoạt động hẳn được chưa; chỉ đọc, không đổi gì.</summary>
public sealed record WardDeactivationCheckDto(string Status, int ActiveStaffCount, int OpenApplicationCount, int DocumentsReadyCount, bool CanDeactivate);
public sealed record WardDeactivatedDto(Guid Id, string Code, string Name, string Status, DateTime? StatusChangedAtUtc, int DocumentsReadyCount);

/// <summary>Ném HttpRequestException/JsonException/OperationCanceledException khi không đọc được Workflow.</summary>
public interface IWardApplicationCounter { Task<WardApplicationCounts> Count(string wardCode, CancellationToken ct); }

public interface IWardAdministration
{
    Task<Result<WardDto>> Rename(Guid actorId, Guid wardId, string? name, CancellationToken ct);
    Task<Result<WardDto>> StopAccepting(Guid actorId, Guid wardId, CancellationToken ct);
    Task<Result<WardDeactivationCheckDto>> DeactivationCheck(Guid actorId, Guid wardId, CancellationToken ct);
    Task<Result<WardDeactivatedDto>> Deactivate(Guid actorId, Guid wardId, CancellationToken ct);
    Task<Result<WardDto>> Reactivate(Guid actorId, Guid wardId, CancellationToken ct);
}

public static class WardErrors
{
    public static readonly Error NotFound = new("ward.not_found", "Không tìm thấy phường.", ErrorKind.NotFound);
    public static readonly Error InvalidName = new("ward.invalid_name", "Tên phường không được để trống và không vượt quá 255 ký tự.", ErrorKind.BadRequest);
    public static readonly Error CodeImmutable = new("ward.code_immutable", "Không được đổi mã phường; chỉ gửi tên mới.", ErrorKind.BadRequest);
    public static readonly Error InvalidFilter = new("ward.invalid_status_filter", "status chỉ nhận ACTIVE, NOT_ACCEPTING, INACTIVE, cách nhau bằng dấu phẩy.", ErrorKind.BadRequest);
    public static readonly Error NameTaken = new("ward.name_taken", "Tên phường đã được dùng cho phường khác.", ErrorKind.Conflict);
    public static readonly Error Inactive = new("ward.inactive", "Phường đã ngừng hoạt động, không gán thêm tài khoản được.", ErrorKind.Conflict);
    public static readonly Error ReactivateFirst = new("ward.invalid_status", "Phường đã ngừng hoạt động; cần kích hoạt lại trước.", ErrorKind.Conflict);
    public static readonly Error StopAcceptingFirst = new("ward.invalid_status", "Phải ngừng nhận hồ sơ mới trước khi ngừng hoạt động phường.", ErrorKind.Conflict);
    public static readonly Error WorkflowUnavailable = new("ward.workflow_unavailable", "Chưa đếm được hồ sơ của phường. Vui lòng thử lại sau.", ErrorKind.ServiceUnavailable);
    public static Error NotEmpty(int staff, int open, int ready) => new("ward.not_empty",
        $"Phường còn {open} hồ sơ dở dang và {staff} tài khoản đang hoạt động. Hãy xử lý hết hồ sơ rồi chuyển cán bộ trước.", ErrorKind.Conflict,
        new Dictionary<string, object?> { ["activeStaffCount"] = staff, ["openApplicationCount"] = open, ["documentsReadyCount"] = ready });
}
