namespace WardMate.RuntimeSettings;

// SYS-SETTINGS-01: danh mục các con số IT_ADMIN được sửa khi hệ thống đang chạy. Chỉ khóa có trong danh mục mới sửa được;
// Min/Max là giới hạn an toàn kỹ thuật. LegacyKey: khóa cấu hình cũ (appsettings/biến môi trường), dùng khi Admin chưa đặt giá trị.
// LegacyScale: khóa cũ là số thập phân (0.55) còn khóa mới là số nguyên đã nhân (55).
public sealed record SettingDefinition(string Key, string Group, string Service, string Label, string Unit, int Min, int Max, int Default,
    string Description, string? LegacyKey = null, int LegacyScale = 1);

public static class SettingGroups
{
    public const string Ai = "AI";
    public const string Deadline = "DEADLINE";
    public const string System = "SYSTEM";
}

public static class SettingKeys
{
    public const string AiDailyPerUser = "ai.dailyRequestsPerUser";
    public const string AiDailyTotal = "ai.dailyRequestsTotal";
    public const string AiGuestDailyTotal = "ai.dailyGuestRequestsTotal";
    public const string AiGuestDailyPerIp = "ai.dailyGuestRequestsPerIp";
    public const string AiGuestPerMinute = "ai.guestRequestsPerMinute";
    public const string AiCitizenAssistPerUser = "ai.dailyCitizenAssistPerUser";
    public const string AiFormLineAssistPerUser = "ai.dailyFormLineAssistPerUser";
    public const string AiMaxOutputTokens = "ai.maxOutputTokens";
    public const string AiReviewTemperature = "ai.reviewTemperaturePercent";
    public const string AiRagTopK = "ai.ragTopK";
    public const string AiRagMinScore = "ai.ragMinScorePercent";
    public const string AiKnowledgePdfMaxMb = "ai.knowledgePdfMaxMb";

    public const string DeadlineWorkingMinutes = "deadline.workingMinutes";
    public const string DeadlineDayStartMinute = "deadline.dayStartMinute";
    public const string DeadlineDayEndMinute = "deadline.dayEndMinute";
    public const string DeadlineWorkingDays = "deadline.workingDaysMask";
    public const string DeadlinePauseOnRevision = "deadline.pauseOnRevision";

    public const string FileSupportingMaxMb = "file.supportingDocumentMaxMb";
    public const string FileDocxMaxMb = "file.docxMaxMb";
    public const string FileAvatarMaxMb = "file.avatarMaxMb";
    public const string FileLeaveAttachmentMaxMb = "file.leaveAttachmentMaxMb";
    public const string LoginMaxFailures = "login.maxFailures";
    public const string LoginWindowMinutes = "login.windowMinutes";
    public const string LoginPerMinutePerIp = "login.requestsPerMinutePerIp";
    public const string AuthAccessTokenMinutes = "auth.accessTokenMinutes";
    public const string AuthRefreshTokenDays = "auth.refreshTokenDays";
    public const string PublicFormsPerMinutePerIp = "public.formsRequestsPerMinutePerIp";
    public const string PublicQrPerMinutePerIp = "public.qrRequestsPerMinutePerIp";
    public const string AnalyticsLookbackDays = "analytics.lookbackDays";
    public const string HealthIntervalSeconds = "system.healthIntervalSeconds";
    public const string HealthRetentionDays = "system.healthRetentionDays";
    public const string BackupRetentionDays = "system.backupRetentionDays";
    public const string AccountSecurityRetentionDays = "system.accountSecurityRetentionDays";
}

public static class SettingCatalog
{
    private const string Aiocr = "AIOCR", Workflow = "APPLICATION_WORKFLOW", Documents = "DOCUMENT_FORM", Iam = "IAM", Analytics = "ANALYTICS_SYSTEM";

    public static readonly SettingDefinition[] All =
    [
        new(SettingKeys.AiDailyPerUser, SettingGroups.Ai, Aiocr, "Lượt AI mỗi người mỗi ngày", "lượt", 0, 10_000, 30,
            "Tổng lượt chat/kiểm giấy tờ/rà soát của một tài khoản trong ngày (không gồm tính năng có hạn mức riêng).", "Assistant:DailyRequestsPerUser"),
        new(SettingKeys.AiDailyTotal, SettingGroups.Ai, Aiocr, "Tổng lượt AI toàn hệ thống mỗi ngày", "lượt", 0, 1_000_000, 500,
            "Trần chung của mọi thao tác AI có giới hạn; vượt thì mọi người nhận 429.", "Assistant:DailyRequestsTotal"),
        new(SettingKeys.AiGuestDailyTotal, SettingGroups.Ai, Aiocr, "Tổng lượt chat của khách mỗi ngày", "lượt", 0, 1_000_000, 200,
            "Khách chưa đăng nhập, cộng chung mọi IP.", "Assistant:DailyGuestRequestsTotal"),
        new(SettingKeys.AiGuestDailyPerIp, SettingGroups.Ai, Aiocr, "Lượt chat của khách mỗi IP mỗi ngày", "lượt", 0, 10_000, 10,
            "Giới hạn cho từng địa chỉ IP chưa đăng nhập.", "Assistant:DailyGuestRequestsPerIp"),
        new(SettingKeys.AiGuestPerMinute, SettingGroups.Ai, Aiocr, "Lượt chat của khách mỗi IP mỗi phút", "lượt/phút", 1, 60, 5,
            "Chống gửi dồn dập từ một IP.", "Assistant:GuestRequestsPerMinute"),
        new(SettingKeys.AiCitizenAssistPerUser, SettingGroups.Ai, Aiocr, "Lượt AI rà soát hồ sơ của người dân mỗi ngày", "lượt", 0, 1_000, 3,
            "Hạn mức riêng của nút \"AI hỗ trợ rà soát hồ sơ\".", "Assistant:DailyCitizenAssistPerUser"),
        new(SettingKeys.AiFormLineAssistPerUser, SettingGroups.Ai, Aiocr, "Lượt AI hỗ trợ điền tờ khai mỗi ngày", "lượt", 0, 1_000, 20,
            "Hạn mức riêng của nút \"AI hỗ trợ dòng này\".", "Assistant:DailyFormLineAssistPerUser"),
        new(SettingKeys.AiMaxOutputTokens, SettingGroups.Ai, Aiocr, "Độ dài tối đa câu trả lời AI", "token", 256, 8192, 4096,
            "Càng lớn câu trả lời càng dài và tốn chi phí hơn.", "Gemini:MaxOutputTokens"),
        new(SettingKeys.AiReviewTemperature, SettingGroups.Ai, Aiocr, "Độ ngẫu nhiên khi AI rà soát", "% (0–200; -1 = mặc định Gemini)", -1, 200, 20,
            "Áp dụng cho rà soát hồ sơ và kiểm giấy tờ. Thấp = ổn định hơn.", "Gemini:ReviewTemperature", 100),
        new(SettingKeys.AiRagTopK, SettingGroups.Ai, Aiocr, "Số nguồn kiến thức AI đọc mỗi câu hỏi", "nguồn", 1, 10, 5,
            "Chỉ có tác dụng khi bật trả lời theo nguồn (RAG).", "Knowledge:TopK"),
        new(SettingKeys.AiRagMinScore, SettingGroups.Ai, Aiocr, "Độ liên quan tối thiểu của nguồn kiến thức", "%", 0, 100, 55,
            "Nguồn có độ liên quan thấp hơn bị bỏ qua.", "Knowledge:MinScore", 100),
        new(SettingKeys.AiKnowledgePdfMaxMb, SettingGroups.Ai, Aiocr, "Dung lượng PDF kiến thức tối đa", "MB", 1, 20, 10,
            "PDF tải lên kho kiến thức của trợ lý AI."),

        new(SettingKeys.DeadlineWorkingMinutes, SettingGroups.Deadline, Workflow, "Thời hạn tiền kiểm", "phút làm việc", 60, 100_000, 2700,
            "Mặc định 2700 phút = 45 giờ làm việc. Chỉ áp dụng cho hồ sơ gửi tiền kiểm sau lúc sửa.", "ReviewDeadline:WorkingMinutes"),
        new(SettingKeys.DeadlineDayStartMinute, SettingGroups.Deadline, Workflow, "Giờ bắt đầu làm việc", "phút từ 00:00 (UTC+07)", 0, 1439, 450,
            "450 = 07:30. Phải nhỏ hơn giờ kết thúc.", "ReviewDeadline:StartMinute"),
        new(SettingKeys.DeadlineDayEndMinute, SettingGroups.Deadline, Workflow, "Giờ kết thúc làm việc", "phút từ 00:00 (UTC+07)", 1, 1440, 990,
            "990 = 16:30. Phải lớn hơn giờ bắt đầu.", "ReviewDeadline:EndMinute"),
        new(SettingKeys.DeadlineWorkingDays, SettingGroups.Deadline, Workflow, "Ngày làm việc trong tuần", "mặt nạ bit", 1, 127, 31,
            "Cộng các số: Thứ Hai 1, Thứ Ba 2, Thứ Tư 4, Thứ Năm 8, Thứ Sáu 16, Thứ Bảy 32, Chủ nhật 64. Mặc định 31 = Thứ Hai–Thứ Sáu."),
        new(SettingKeys.DeadlinePauseOnRevision, SettingGroups.Deadline, Workflow, "Tạm dừng hạn khi chờ bổ sung", "0 = không, 1 = có", 0, 1, 1,
            "Có = thời gian chờ người dân bổ sung không tính vào hạn.", "ReviewDeadline:PauseOnRevision"),

        new(SettingKeys.FileSupportingMaxMb, SettingGroups.System, Documents, "Dung lượng giấy tờ kèm theo tối đa", "MB", 1, 20, 20,
            "Ảnh/PDF/DOCX người dân tải lên cho một mục giấy tờ."),
        new(SettingKeys.FileDocxMaxMb, SettingGroups.System, Documents, "Dung lượng tệp DOCX tối đa", "MB", 1, 20, 20,
            "Mẫu tờ khai và tờ khai DOCX tải lên."),
        new(SettingKeys.FileAvatarMaxMb, SettingGroups.System, Iam, "Dung lượng ảnh đại diện tối đa", "MB", 1, 20, 10, "Ảnh trước khi nén."),
        new(SettingKeys.FileLeaveAttachmentMaxMb, SettingGroups.System, Workflow, "Dung lượng tệp đính kèm đơn nghỉ tối đa", "MB", 1, 20, 10,
            "Tệp minh chứng của đơn nghỉ phép."),
        new(SettingKeys.LoginMaxFailures, SettingGroups.System, Iam, "Số lần đăng nhập sai trước khi khóa tạm", "lần", 3, 100, 10,
            "Đếm trong khoảng thời gian bên dưới.", "Login:MaxFailures"),
        new(SettingKeys.LoginWindowMinutes, SettingGroups.System, Iam, "Thời gian đếm đăng nhập sai", "phút", 1, 1440, 15,
            "Cũng là thời gian khóa tạm.", "Login:WindowMinutes"),
        new(SettingKeys.LoginPerMinutePerIp, SettingGroups.System, Iam, "Lượt gọi đăng nhập mỗi IP mỗi phút", "lượt/phút", 5, 1000, 30,
            "Chống dò mật khẩu.", "Login:MaxRequestsPerMinutePerIp"),
        new(SettingKeys.AuthAccessTokenMinutes, SettingGroups.System, Iam, "Thời hạn phiên đăng nhập (access token)", "phút", 1, 60, 15,
            "Token mới cấp sau khi sửa mới dùng giá trị mới.", "Jwt:AccessTokenMinutes"),
        new(SettingKeys.AuthRefreshTokenDays, SettingGroups.System, Iam, "Thời hạn ghi nhớ đăng nhập (refresh token)", "ngày", 1, 30, 7,
            "Token mới cấp sau khi sửa mới dùng giá trị mới.", "Jwt:RefreshTokenDays"),
        new(SettingKeys.PublicFormsPerMinutePerIp, SettingGroups.System, Documents, "Lượt tải mẫu công khai mỗi IP mỗi phút", "lượt/phút", 5, 1000, 60,
            "API mẫu tờ khai không cần đăng nhập.", "PublicForms:MaxRequestsPerMinutePerIp"),
        new(SettingKeys.PublicQrPerMinutePerIp, SettingGroups.System, Documents, "Lượt tra QR công khai mỗi IP mỗi phút", "lượt/phút", 5, 1000, 30,
            "Trang kiểm tra mã QR.", "PublicQr:MaxRequestsPerMinutePerIp"),
        new(SettingKeys.AnalyticsLookbackDays, SettingGroups.System, Analytics, "Số ngày thống kê tính lại mỗi lần", "ngày", 1, 366, 7,
            "Tác vụ tổng hợp thống kê tính lại bao nhiêu ngày gần nhất.", "Analytics:LookbackDays"),
        new(SettingKeys.HealthIntervalSeconds, SettingGroups.System, Analytics, "Chu kỳ kiểm tra sức khỏe dịch vụ", "giây", 30, 3600, 300,
            "Áp dụng từ lần kiểm tra kế tiếp.", "SystemHealth:IntervalSeconds"),
        new(SettingKeys.HealthRetentionDays, SettingGroups.System, Analytics, "Số ngày giữ lịch sử sức khỏe dịch vụ", "ngày", 1, 3650, 30,
            "Bản ghi cũ hơn bị xóa.", "SystemHealth:RetentionDays"),
        new(SettingKeys.BackupRetentionDays, SettingGroups.System, Analytics, "Số ngày giữ bản sao lưu", "ngày", 1, 3650, 30,
            "Bản sao lưu cũ hơn bị xóa.", "SystemBackups:RetentionDays"),
        new(SettingKeys.AccountSecurityRetentionDays, SettingGroups.System, Iam, "Số ngày giữ nhật ký bảo mật tài khoản", "ngày", 2, 365, 30,
            "OTP và lần đăng nhập sai cũ hơn bị xóa.", "AccountSecurity:RetentionDays"),
    ];

    private static readonly Dictionary<string, SettingDefinition> ByKey = All.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public static SettingDefinition? Find(string key) => ByKey.GetValueOrDefault(key);

    /// <summary>Kiểm giá trị mới của một khóa cùng các giá trị hiện hành của khóa liên quan. Trả lỗi tiếng Việt, null khi hợp lệ.</summary>
    public static string? Validate(string key, int value, Func<string, int> current)
    {
        var d = Find(key);
        if (d is null) return "Khóa cấu hình không được hỗ trợ.";
        if (value < d.Min || value > d.Max) return $"\"{d.Label}\" phải từ {d.Min} đến {d.Max} ({d.Unit}).";
        var start = key == SettingKeys.DeadlineDayStartMinute ? value : current(SettingKeys.DeadlineDayStartMinute);
        var end = key == SettingKeys.DeadlineDayEndMinute ? value : current(SettingKeys.DeadlineDayEndMinute);
        if (key is SettingKeys.DeadlineDayStartMinute or SettingKeys.DeadlineDayEndMinute && start >= end)
            return "Giờ bắt đầu làm việc phải nhỏ hơn giờ kết thúc.";
        return null;
    }
}
