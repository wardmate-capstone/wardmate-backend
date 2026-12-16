namespace WardMate.Services.ApplicationWorkflow.Application;

/// <summary>
/// WF-CLAIM-SHIFT-01: cán bộ chỉ được nhận hồ sơ mới (tự nhận, hoặc được Manager giao/chuyển) khi đang trong ca làm
/// của phường và không trong thời gian nghỉ đã duyệt. Hồ sơ đã nhận trước đó vẫn xử lý được ngoài ca, ngày nghỉ và ngày lễ.
/// </summary>
public interface IOfficerShiftGuard
{
    /// <summary>Lý do cán bộ chưa được nhận hồ sơ lúc này (NO_ACTIVE_SHIFT, APPROVED_LEAVE); mảng rỗng nghĩa là được nhận.</summary>
    Task<string[]> ClaimBlockers(Guid officerId, string wardCode, CancellationToken ct);
}

public static class OfficerShiftMessages
{
    public const string SelfCode = "no_active_shift";
    public const string Self = "Bạn chỉ được nhận hồ sơ mới trong ca làm việc của mình (không trong thời gian nghỉ đã duyệt). Hồ sơ đã nhận trước đó vẫn xử lý bình thường.";
    public const string TargetCode = "officer_unavailable";
    public const string Target = "Cán bộ đích cần đang trong ca làm hiện tại và không trong thời gian nghỉ đã duyệt.";
}
