using WardMate.Services.AIOCR.Application;
using WardMate.Services.AIOCR.Domain;

namespace WardMate.UnitTests.Aiocr;

// AI-USAGE-STATS-01: tổng lượt ≠ số người dùng duy nhất; kỳ thống kê theo giờ Việt Nam.
public sealed class AiUsageStatsTests
{
    private static readonly Guid An = Guid.NewGuid(), Binh = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 2);

    // Giờ Việt Nam → UTC.
    private static AiUsageLogRow Log(int day, int hour, Guid? user, string op = AiOperations.Chat, string outcome = AiOutcomes.Success) =>
        new(new DateTime(2026, 12, day, hour, 0, 0, DateTimeKind.Utc).AddHours(-7), user, op, outcome);

    [Fact]
    public void Separates_total_requests_from_unique_users()
    {
        var logs = new[]
        {
            Log(1, 8, An), Log(1, 9, An), Log(1, 10, Binh, AiOperations.ChatRag),
            Log(2, 8, An), Log(2, 9, An, AiOperations.CitizenAssist), Log(2, 10, An, AiOperations.CitizenAssist, AiOutcomes.Failed),
            Log(2, 11, null), Log(2, 12, null),
            Log(2, 13, Binh, AiOperations.FormLineAssist, AiOutcomes.Rejected),
            Log(2, 14, null, AiOperations.EmbedQuery)                                  // không phải thao tác người dùng
        };
        var s = AiUsageStats.Summarize(From, To, logs, DateTime.UtcNow);

        Assert.Equal(8, s.TotalRequests);         // thành công + lỗi, không gồm bị từ chối
        Assert.Equal((7, 1, 1), (s.Success, s.Failed, s.Rejected));
        Assert.Equal(2, s.UniqueUsers);           // An và Bình, dù An dùng 5 lượt
        Assert.Equal((6, 2), (s.SignedInRequests, s.GuestRequests));
        Assert.Equal((6, 2), (s.ChatRequests, s.ChatUniqueUsers));

        var citizen = s.ByOperation.Single(o => o.Operation == AiOperations.CitizenAssist);
        Assert.Equal((2, 1, 1, 1), (citizen.Requests, citizen.Success, citizen.Failed, citizen.UniqueUsers));
        Assert.Equal("Người dân nhờ AI rà soát hồ sơ", citizen.Label);
        var formLine = s.ByOperation.Single(o => o.Operation == AiOperations.FormLineAssist);
        Assert.Equal((0, 1, 0), (formLine.Requests, formLine.Rejected, formLine.UniqueUsers));
        Assert.DoesNotContain(s.ByOperation, o => o.Operation == AiOperations.EmbedQuery);

        // Mỗi ngày An đều được đếm, nhưng cả kỳ chỉ 1 lần → tổng người theo ngày (2 + 1) ≠ uniqueUsers (2).
        Assert.Equal([new AiUsageByDate(From, 3, 2, 0, 0), new AiUsageByDate(To, 5, 1, 2, 1)], s.ByDate);
    }

    [Fact]
    public void Period_follows_vietnam_days_and_states_source()
    {
        var logs = new[]
        {
            Log(1, 0, An),                                   // 00:00 ngày 1 giờ VN → trong kỳ
            Log(30, 23, Binh).With(new DateTime(2026, 11, 30, 23, 59, 0, DateTimeKind.Utc).AddHours(-7)), // trước kỳ
            Log(3, 0, Binh)                                  // 00:00 ngày 3 → ngoài kỳ
        };
        var s = AiUsageStats.Summarize(From, To, logs, DateTime.UtcNow);

        Assert.Equal((1, 1), (s.TotalRequests, s.UniqueUsers));
        Assert.Equal(new DateTime(2026, 11, 30, 17, 0, 0, DateTimeKind.Utc), s.PeriodStartUtc);
        Assert.Equal(new DateTime(2026, 12, 2, 17, 0, 0, DateTimeKind.Utc), s.PeriodEndUtc);
        Assert.Equal(2, s.Days);
        Assert.Contains("ai_request_logs", s.DataSource);
        Assert.Contains("UTC+07", s.TimeZone);
        Assert.Contains(s.Definitions, d => d.Field == "uniqueUsers");
        Assert.Contains(s.Definitions, d => d.Field == "guestRequests" && d.Meaning.Contains("không đếm được số khách duy nhất"));
    }
}

internal static class AiUsageLogRowTestExtensions
{
    public static AiUsageLogRow With(this AiUsageLogRow row, DateTime createdAtUtc) => row with { CreatedAtUtc = createdAtUtc };
}
