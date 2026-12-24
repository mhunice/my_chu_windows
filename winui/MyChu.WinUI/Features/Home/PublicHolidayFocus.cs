using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.Home;

public sealed record PublicHolidayFocusItem(string Id, string Title, string Subtitle, DateOnly Date);

/// <summary>对照原版 home_focus_service 的公共节假日焦点：只看今天与明天。</summary>
public static class PublicHolidayFocus
{
    public static List<PublicHolidayFocusItem> Build(IReadOnlyList<PublicHolidayDay> days, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var tomorrow = today.AddDays(1);
        var todayHolidayNames = days
            .Where(day => day.Date == today && day.IsOffDay)
            .Select(day => day.Name.Trim())
            .Where(name => name.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
        var tomorrowDays = days.Where(day => day.Date == tomorrow).ToList();
        var makeup = tomorrowDays.Where(day => !day.IsOffDay).ToList();
        var holidays = tomorrowDays.Where(day => day.IsOffDay).ToList();
        var holidayNames = JoinNames(holidays);
        var holidayStartsTomorrow = holidays.Any(holiday =>
            !todayHolidayNames.Contains(holiday.Name.Trim()));
        var items = new List<PublicHolidayFocusItem>();
        if (makeup.Count > 0)
        {
            items.Add(new PublicHolidayFocusItem(
                $"public-holiday:{tomorrow:yyyy-MM-dd}:makeup",
                "明日调休上课",
                $"{JoinNames(makeup)}调休 · 星期{WeekdayLabel(tomorrow.DayOfWeek)}",
                tomorrow));
        }
        if (holidays.Count > 0)
        {
            items.Add(new PublicHolidayFocusItem(
                $"public-holiday:{tomorrow:yyyy-MM-dd}:holiday",
                $"{holidayNames}假期",
                holidayStartsTomorrow ? "明天开始" : "假期中",
                tomorrow));
        }
        return items;
    }

    private static string JoinNames(IEnumerable<PublicHolidayDay> days) =>
        string.Join("、", days.Select(day => day.Name.Trim())
            .Where(name => name.Length > 0).Distinct(StringComparer.Ordinal));

    private static string WeekdayLabel(DayOfWeek dayOfWeek) =>
        "一二三四五六日"[((int)dayOfWeek + 6) % 7].ToString();
}
