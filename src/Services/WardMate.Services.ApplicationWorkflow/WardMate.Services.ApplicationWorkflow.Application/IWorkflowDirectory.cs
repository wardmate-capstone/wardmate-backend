namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed record WorkflowAccess(Guid UserId, string? WardCode, string[] Roles, string[] Permissions, int[]? AssignedCategories = null, string? FullName = null);
public interface IWorkflowDirectory
{
    Task<WorkflowAccess?> Access(string token, CancellationToken ct);
    Task<OfficerTarget?> Officer(Guid id, string token, CancellationToken ct); 
    /// <summary>WARD-LIFECYCLE-01: ACTIVE, NOT_ACCEPTING hoặc INACTIVE; null nếu không có phường này.</summary>
    Task<string?> WardStatus(string code, CancellationToken ct);
    Task<string?> WardName(string code, CancellationToken ct);
}

/// <summary>WARD-LIFECYCLE-01: chỉ phường ACTIVE nhận hồ sơ mới (tạo nháp và nộp lần đầu). Nộp lại hồ sơ NEED_REVISION không qua bước này.</summary>
public static class WardAcceptance
{
    public const string Active = "ACTIVE", NotAccepting = "NOT_ACCEPTING", Inactive = "INACTIVE";
    public static async Task<WorkflowError?> Blocker(IWorkflowDirectory directory, string wardCode, CancellationToken ct)
    {
        try
        {
            return await directory.WardStatus(wardCode, ct) switch
            {
                null => new(400, "application.invalid_ward", "Phường/xã tiếp nhận không tồn tại."),
                Active => null,
                Inactive => new(409, "ward.inactive", "Phường/xã này đã ngừng hoạt động. Vui lòng chọn phường/xã khác."),
                _ => new(409, "ward.not_accepting", "Phường/xã này đang tạm ngừng nhận hồ sơ mới. Vui lòng chọn phường/xã khác.")
            };
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is OperationCanceledException && !ct.IsCancellationRequested)
        { return new(503, "application.iam_unavailable", "Chưa thể xác minh phường/xã với IAM."); }
    }
}
