using System.Globalization;

namespace MyChu_WinUI.Features.ClassroomUsage;

public enum TeachingScheduleMode
{
    Weishui,
    SouthCampus,
}

public sealed record TeachingPeriodTime(int Period, int StartMinute, int EndMinute)
{
    private static string FormatMinutes(int minute) =>
        $"{(minute / 60):00}:{(minute % 60):00}";
    public string StartText => FormatMinutes(StartMinute);
    public string EndText => FormatMinutes(EndMinute);
    public string RangeText => $"{StartText}–{EndText}";
}

public sealed class TeachingSchedule
{
    private readonly IReadOnlyList<TeachingPeriodTime> _periods;

    public TeachingSchedule(TeachingScheduleMode mode, IReadOnlyList<TeachingPeriodTime> periods)
    {
        Mode = mode;
        _periods = periods;
    }

    public TeachingScheduleMode Mode { get; }

    public TeachingPeriodTime? Period(int number) =>
        number >= 1 && number <= _periods.Count ? _periods[number - 1] : null;

    public TeachingPeriodTime? Range(int startPeriod, int endPeriod)
    {
        var start = Period(startPeriod);
        var end = Period(endPeriod);
        if (start is null || end is null || endPeriod < startPeriod) return null;
        return new TeachingPeriodTime(start.Period, start.StartMinute, end.EndMinute);
    }

    private static string FormatMinutes(int minute) =>
        $"{(minute / 60):00}:{(minute % 60):00}";
}

public static class TeachingSchedules
{
    private static readonly TeachingSchedule Weishui = new(TeachingScheduleMode.Weishui,
    [
        new(1, 8 * 60 + 30, 9 * 60 + 15),
        new(2, 9 * 60 + 20, 10 * 60 + 5),
        new(3, 10 * 60 + 25, 11 * 60 + 10),
        new(4, 11 * 60 + 15, 12 * 60),
        new(5, 14 * 60, 14 * 60 + 45),
        new(6, 14 * 60 + 50, 15 * 60 + 35),
        new(7, 15 * 60 + 55, 16 * 60 + 40),
        new(8, 16 * 60 + 45, 17 * 60 + 30),
        new(9, 19 * 60, 19 * 60 + 45),
        new(10, 19 * 60 + 50, 20 * 60 + 35),
        new(11, 20 * 60 + 40, 21 * 60 + 25),
    ]);

    private static readonly TeachingSchedule SouthCampus = new(TeachingScheduleMode.SouthCampus,
    [
        new(1, 8 * 60, 8 * 60 + 45),
        new(2, 8 * 60 + 55, 9 * 60 + 40),
        new(3, 10 * 60 + 10, 10 * 60 + 55),
        new(4, 11 * 60 + 5, 11 * 60 + 50),
        new(5, 14 * 60, 14 * 60 + 45),
        new(6, 14 * 60 + 55, 15 * 60 + 40),
        new(7, 16 * 60, 16 * 60 + 45),
        new(8, 16 * 60 + 55, 17 * 60 + 40),
        new(9, 19 * 60, 19 * 60 + 45),
        new(10, 19 * 60 + 55, 20 * 60 + 40),
        new(11, 20 * 60 + 50, 21 * 60 + 35),
    ]);

    public static TeachingSchedule For(TeachingScheduleMode mode) =>
        mode == TeachingScheduleMode.Weishui ? Weishui : SouthCampus;

    /// <summary>Port of ClassroomUsageService.scheduleModeForLocation.</summary>
    public static TeachingScheduleMode ModeForLocation(
        IReadOnlyList<RoomLocationNode> campuses, string? locationId, TeachingScheduleMode fallback)
    {
        if (string.IsNullOrEmpty(locationId) || locationId == "0") return fallback;
        foreach (var campus in campuses)
        {
            if (campus.FindById(locationId) is null) continue;
            if (campus.Name.Contains("北校区", StringComparison.Ordinal)) return TeachingScheduleMode.Weishui;
            if (campus.Name.Contains("南校区", StringComparison.Ordinal)) return TeachingScheduleMode.SouthCampus;
            return fallback;
        }
        return fallback;
    }
}

public sealed record TimeSpanOption(int? Hours, string Label)
{
    public static readonly IReadOnlyList<TimeSpanOption> All =
    [
        new(1, "1 小时"),
        new(2, "2 小时"),
        new(3, "3 小时"),
        new(4, "4 小时"),
        new(5, "5 小时"),
        new(6, "6 小时"),
        new(null, "至当日结束"),
    ];

    public static readonly TimeSpanOption TwoHours = All[1];
}

public static class TimeFormatting
{
    public static string FromMinutes(int totalMinutes) =>
        $"{(totalMinutes / 60):00}:{(totalMinutes % 60):00}";
}
