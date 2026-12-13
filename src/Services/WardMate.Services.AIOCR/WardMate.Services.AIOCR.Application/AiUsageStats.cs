using WardMate.Services.AIOCR.Domain;

namespace WardMate.Services.AIOCR.Application;

// AI-USAGE-STATS-01: tách "tổng lượt sử dụng" và "số người dùng duy nhất", kèm nguồn dữ liệu và kỳ thống kê.
public sealed record AiUsageLogRow(DateTime CreatedAtUtc, Guid? UserId, string Operation, string Outcome);

public sealed record AiUsageByOperation(string Operation, string Label, int Requests, int Success, int Failed, int Rejected,
    int UniqueUsers, int GuestRequests);

public sealed record AiUsageByDate(DateOnly Date, int Requests, int UniqueUsers, int GuestRequests, int Rejected);

public sealed record AiUsageDefinition(string Field, string Meaning);

public sealed record AiUsageSummary(
    DateOnly From, DateOnly To, string TimeZone, DateTime PeriodStartUtc, DateTime PeriodEndUtc, int Days,
    string DataSource, DateTime GeneratedAtUtc,
    int TotalRequests, int Success, int Failed, int Rejected,
    int UniqueUsers, int SignedInRequests, int GuestRequests,
    int ChatRequests, int ChatUniqueUsers,
    IReadOnlyList<AiUsageByOperation> ByOperation, IReadOnlyList<AiUsageByDate> ByDate,
    IReadOnlyList<AiUsageDefinition> Definitions);

public static class AiUsageStats
{
    public const string TimeZone = "UTC+07:00 (giờ Việt Nam)";

    public const string DataSource =
        "Nhật ký gọi AI của dịch vụ AIOCR (bảng ai_request_logs). Mỗi lần người dùng gọi một chức năng AI ghi một dòng, "
        + "kể cả lần bị từ chối vì hết lượt. Không lưu nội dung câu hỏi, câu trả lời hay tệp.";

    private static readonly string[] ChatOperations = [AiOperations.Chat, AiOperations.ChatRag];

    public static string Label(string operation) => operation switch
    {
        AiOperations.Chat => "Trợ lý AI trả lời câu hỏi",
        AiOperations.ChatRag => "Trợ lý AI trả lời có tra cứu kho kiến thức",
        AiOperations.CccdExtract => "Đọc thông tin CCCD",
        AiOperations.DocumentVerify => "Kiểm tra một giấy tờ",
        AiOperations.DossierAssist => "Cán bộ nhờ AI rà soát hồ sơ",
        AiOperations.CitizenAssist => "Người dân nhờ AI rà soát hồ sơ",
        AiOperations.FormLineAssist => "AI hỗ trợ điền từng dòng tờ khai",
        _ => operation
    };

    public static readonly IReadOnlyList<AiUsageDefinition> Definitions =
    [
        new("totalRequests", "Tổng lượt sử dụng: số lần AI thực sự được gọi trong kỳ (thành công + lỗi). Một người hỏi 5 lần tính 5 lượt."),
        new("uniqueUsers", "Số người dùng duy nhất: số tài khoản đã đăng nhập khác nhau có ít nhất 1 lượt trong kỳ. Một người hỏi 5 lần chỉ tính 1."),
        new("guestRequests", "Lượt của khách chưa đăng nhập (chỉ chatbot công khai). Hệ thống không lưu IP nên không đếm được số khách duy nhất."),
        new("rejected", "Lượt bị từ chối vì hết hạn mức trong ngày. Không gọi AI, không nằm trong tổng lượt sử dụng."),
        new("failed", "Lượt đã gọi AI nhưng lỗi (AI quá tải, hết thời gian, trả lời không hợp lệ)."),
        new("chatRequests", "Lượt của trợ lý AI dạng hỏi đáp (CHAT và CHAT_RAG gộp lại)."),
        new("byDate", "Theo từng ngày giờ Việt Nam. Số người duy nhất của các ngày KHÔNG cộng lại được: một người dùng 3 ngày được tính ở cả 3 ngày nhưng chỉ 1 lần trong uniqueUsers của cả kỳ."),
        new("byOperation", "Theo từng chức năng. Số người duy nhất của các chức năng cũng KHÔNG cộng lại được."),
        new("period", "Kỳ thống kê từ 00:00 ngày from đến hết 23:59 ngày to, giờ Việt Nam. Chỉ tính các chức năng người dùng bấm; lượt tạo vector cho kho kiến thức không tính.")
    ];

    public static (DateTime Start, DateTime End) PeriodUtc(DateOnly from, DateOnly to) =>
        (DateTime.SpecifyKind(from.ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc),
         DateTime.SpecifyKind(to.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc));

    public static AiUsageSummary Summarize(DateOnly from, DateOnly to, IEnumerable<AiUsageLogRow> logs, DateTime generatedAtUtc)
    {
        var (start, end) = PeriodUtc(from, to);
        var rows = logs.Where(r => r.CreatedAtUtc >= start && r.CreatedAtUtc < end && AiOperations.Limited.Contains(r.Operation)).ToList();
        var used = rows.Where(r => r.Outcome != AiOutcomes.Rejected).ToList();

        static int Users(IEnumerable<AiUsageLogRow> r) => r.Where(x => x.UserId is not null).Select(x => x.UserId).Distinct().Count();

        var byOperation = rows.GroupBy(r => r.Operation).OrderBy(g => Array.IndexOf(AiOperations.Limited, g.Key))
            .Select(g =>
            {
                var u = g.Where(r => r.Outcome != AiOutcomes.Rejected).ToList();
                return new AiUsageByOperation(g.Key, Label(g.Key), u.Count, g.Count(r => r.Outcome == AiOutcomes.Success),
                    g.Count(r => r.Outcome == AiOutcomes.Failed), g.Count(r => r.Outcome == AiOutcomes.Rejected), Users(u),
                    u.Count(r => r.UserId is null));
            }).ToList();

        var byDate = rows.GroupBy(r => DateOnly.FromDateTime(r.CreatedAtUtc.AddHours(7))).OrderBy(g => g.Key)
            .Select(g =>
            {
                var u = g.Where(r => r.Outcome != AiOutcomes.Rejected).ToList();
                return new AiUsageByDate(g.Key, u.Count, Users(u), u.Count(r => r.UserId is null), g.Count(r => r.Outcome == AiOutcomes.Rejected));
            }).ToList();

        var chat = used.Where(r => ChatOperations.Contains(r.Operation)).ToList();
        return new AiUsageSummary(from, to, TimeZone, start, end, to.DayNumber - from.DayNumber + 1, DataSource, generatedAtUtc,
            used.Count, used.Count(r => r.Outcome == AiOutcomes.Success), used.Count(r => r.Outcome == AiOutcomes.Failed),
            rows.Count(r => r.Outcome == AiOutcomes.Rejected),
            Users(used), used.Count(r => r.UserId is not null), used.Count(r => r.UserId is null),
            chat.Count, Users(chat), byOperation, byDate, Definitions);
    }
}
