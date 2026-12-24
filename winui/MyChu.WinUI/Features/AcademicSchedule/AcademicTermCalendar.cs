using System.Globalization;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>
/// Term start dates used to answer “which teaching week is today?” and to put
/// real dates over the weekly grid. The current academic year is pinned from
/// the published 2026-2027 calendar; unknown terms fall back to the imported
/// schedule rather than guessing.
/// </summary>
internal static class AcademicTermCalendar
{
    private static readonly Dictionary<(int StartYear, int Term), DateOnly> StartDates = new()
    {
        [(2026, 1)] = new DateOnly(2026, 8, 31),
        [(2026, 2)] = new DateOnly(2027, 3, 1),
    };

    private static readonly Regex SemesterPattern = new(
        @"^(\d{4})-(\d{4})\s*学年\s*(?:第)?\s*([12一二])\s*学期$",
        RegexOptions.CultureInvariant);

    public static DateOnly? StartOf(AcademicSchedule schedule)
    {
        var match = SemesterPattern.Match((schedule.SemesterLabel ?? string.Empty).Trim());
        if (!match.Success) return null;
        if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var startYear))
        {
            return null;
        }
        var term = match.Groups[3].Value is "2" or "二" ? 2 : 1;
        return StartDates.TryGetValue((startYear, term), out var date) ? date : null;
    }

    public static int? CurrentWeek(AcademicSchedule schedule)
    {
        if (StartOf(schedule) is not { } start) return null;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var offset = today.DayNumber - start.DayNumber;
        if (offset < 0) return 1;
        var week = offset / 7 + 1;
        return week > Math.Max(1, schedule.MaxWeek)
            ? Math.Max(1, schedule.MaxWeek)
            : week;
    }

    public static DateOnly? DateFor(AcademicSchedule schedule, int week, int weekday)
    {
        if (StartOf(schedule) is not { } start) return null;
        if (week < 1 || weekday is < 1 or > 7) return null;
        return start.AddDays((week - 1) * 7 + (weekday - 1));
    }
}
