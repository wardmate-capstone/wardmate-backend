using WardMate.RuntimeSettings;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Application;

// SYS-SETTINGS-01: IT_ADMIN đổi thời hạn tiền kiểm và giờ làm việc khi hệ thống đang chạy. Chính sách được chụp vào hồ sơ
// lúc gửi tiền kiểm (DeadlinePolicySnapshot), nên giá trị mới chỉ áp dụng cho hồ sơ gửi sau lúc sửa; hồ sơ đang chạy giữ hạn cũ.
public static class ReviewDeadlineSettings
{
    public static ReviewDeadlinePolicy Effective(ReviewDeadlinePolicy configured, IRuntimeSettings settings)
    {
        var mask = settings.Get(SettingKeys.DeadlineWorkingDays);
        var policy = new ReviewDeadlinePolicy
        {
            Enabled = configured.Enabled, Applicable = configured.Applicable, Code = configured.Code, Version = configured.Version,
            CalendarCode = configured.CalendarCode, CalendarVersion = configured.CalendarVersion, Holidays = configured.Holidays,
            WorkingMinutes = settings.Get(SettingKeys.DeadlineWorkingMinutes),
            StartMinute = settings.Get(SettingKeys.DeadlineDayStartMinute),
            EndMinute = settings.Get(SettingKeys.DeadlineDayEndMinute),
            PauseOnRevision = settings.Get(SettingKeys.DeadlinePauseOnRevision) == 1,
            WorkingDays = WorkingDays(mask)
        };
        // Giá trị lỗi (ví dụ bắt đầu ≥ kết thúc do sửa lệch hai khóa) thì giữ chính sách cấu hình, không làm hỏng việc gửi hồ sơ.
        try { if (policy.Enabled) policy.Validate(); return policy; }
        catch (InvalidOperationException) { return configured; }
    }

    // Thứ Hai = 1, Thứ Ba = 2, … Thứ Bảy = 32, Chủ nhật = 64.
    public static DayOfWeek[] WorkingDays(int mask) =>
        new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Where((_, i) => (mask & (1 << i)) != 0).ToArray();

    public static int Mask(IEnumerable<DayOfWeek> days) =>
        days.Distinct().Sum(d => 1 << (d == DayOfWeek.Sunday ? 6 : (int)d - 1));
}
