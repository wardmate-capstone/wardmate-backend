using System.Globalization;

namespace WardMate.Services.ApplicationWorkflow.Application;

public sealed record PresetHoliday(DateOnly Date, string Reason, bool IsSubstitute = false);

/// <summary>
/// Sinh danh sách ngày nghỉ lễ tiêu chuẩn của Việt Nam theo năm dương lịch (giờ Việt Nam UTC+07:00),
/// gồm các ngày lễ dương lịch cố định, Tết Nguyên Đán &amp; Giỗ Tổ Hùng Vương (âm lịch) và ngày nghỉ bù cuối tuần.
/// </summary>
public static class VietnamHolidayCalendar
{
    private static readonly ChineseLunisolarCalendar Lunar = new();

    public static PresetHoliday[] Generate(int year, bool includeSubstituteDays = true, bool nationalDayAdjacentBefore = false)
    {
        if (year is < 2000 or > 2100)
            throw new ArgumentOutOfRangeException(nameof(year), "Năm phải nằm trong khoảng 2000–2100.");

        var statutory = new List<(DateOnly Date, string Reason)>();

        // 1. Tết Dương lịch (01/01)
        statutory.Add((new DateOnly(year, 1, 1), $"Tết Dương lịch {year}"));

        // 2. Tết Nguyên Đán (5 ngày liên tiếp từ 29/30 tháng Chạp đến hết mùng 4 Tết)
        var tetFirst = LunarToSolar(year, 1, 1);
        var tetLabels = new[]
        {
            $"Tết Nguyên Đán {year} (ngày 1/5)",
            $"Tết Nguyên Đán {year} (Mùng 1 Tết)",
            $"Tết Nguyên Đán {year} (Mùng 2 Tết)",
            $"Tết Nguyên Đán {year} (Mùng 3 Tết)",
            $"Tết Nguyên Đán {year} (Mùng 4 Tết)"
        };
        for (var offset = -1; offset <= 3; offset++)
        {
            var date = tetFirst.AddDays(offset);
            if (date.Year == year)
                statutory.Add((date, tetLabels[offset + 1]));
        }

        // 3. Giỗ Tổ Hùng Vương (10/03 Âm lịch)
        var hungKings = LunarToSolar(year, 3, 10);
        if (hungKings.Year == year)
            statutory.Add((hungKings, $"Giỗ Tổ Hùng Vương {year} (10/03 Âm lịch)"));

        // 4. Ngày Chiến thắng 30/04 và Quốc tế Lao động 01/05
        statutory.Add((new DateOnly(year, 4, 30), $"Ngày Giải phóng miền Nam, thống nhất đất nước {year} (30/04)"));
        statutory.Add((new DateOnly(year, 5, 1), $"Ngày Quốc tế Lao động {year} (01/05)"));

        // 5. Quốc khánh 02/09 + 1 ngày liền kề (01/09 hoặc mặc định 03/09)
        var adjacentDate = nationalDayAdjacentBefore ? new DateOnly(year, 9, 1) : new DateOnly(year, 9, 3);
        statutory.Add((new DateOnly(year, 9, 2), $"Ngày Quốc khánh {year} (02/09)"));
        statutory.Add((adjacentDate, $"Nghỉ liền kề Quốc khánh {year} ({adjacentDate:dd/MM})"));

        var map = new Dictionary<DateOnly, PresetHoliday>();
        foreach (var (date, reason) in statutory.OrderBy(x => x.Date))
        {
            if (!map.ContainsKey(date))
                map[date] = new PresetHoliday(date, reason, IsSubstitute: false);
        }

        if (includeSubstituteDays)
        {
            foreach (var item in map.Values.OrderBy(x => x.Date).ToArray())
            {
                if (item.Date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                    continue;

                var candidate = item.Date.AddDays(1);
                while (candidate.Year == year &&
                       (candidate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || map.ContainsKey(candidate)))
                {
                    candidate = candidate.AddDays(1);
                }

                if (candidate.Year == year && !map.ContainsKey(candidate))
                {
                    map[candidate] = new PresetHoliday(
                        candidate,
                        $"Nghỉ bù {item.Reason}",
                        IsSubstitute: true);
                }
            }
        }

        return map.Values.OrderBy(x => x.Date).ToArray();
    }

    private static DateOnly LunarToSolar(int lunarYear, int lunarMonth, int lunarDay)
    {
        var leap = Lunar.GetLeapMonth(lunarYear);
        var rawMonth = leap > 0 && lunarMonth >= leap ? lunarMonth + 1 : lunarMonth;
        var dt = Lunar.ToDateTime(lunarYear, rawMonth, lunarDay, 0, 0, 0, 0);
        return DateOnly.FromDateTime(dt);
    }
}
