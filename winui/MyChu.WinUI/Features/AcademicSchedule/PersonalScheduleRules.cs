using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>Pure conflict/overlap rules extracted for offline tests.</summary>
public static partial class PersonalScheduleRules
{
    [GeneratedRegex(@"^\s*$")]
    private static partial Regex BlankPattern();

    public static bool CanSave(string courseName, int weekday, int startPeriod, int endPeriod, int maxWeek) =>
        !BlankPattern().IsMatch(courseName) &&
        weekday is >= 1 and <= 7 &&
        startPeriod >= 1 && endPeriod >= startPeriod && endPeriod <= maxWeek;

    /// <summary>True when two entries share weekday and any period, ignoring identity.</summary>
    public static bool Overlaps(int weekdayA, int startA, int endA, int weekdayB, int startB, int endB) =>
        weekdayA == weekdayB && startA <= endB && endA >= startB;

    /// <summary>True when an entry covers the given week; empty weeks list means every week.</summary>
    public static bool CoversWeek(IReadOnlyList<int> weeks, int week) =>
        weeks.Count == 0 || weeks.Contains(week);

    /// <summary>对照原版 isVisibleInWeek：周次与实践周都为空表示每周都上。</summary>
    public static bool IsVisibleInWeek(IReadOnlyList<int> weeks, IReadOnlyList<int> practiceWeeks, int week) =>
        (weeks.Count == 0 && practiceWeeks.Count == 0) ||
        weeks.Contains(week) || practiceWeeks.Contains(week);

    /// <summary>对照原版 academicScheduleEntryConflicts：同星期、节次重叠且存在共同周次。</summary>
    public static bool Conflicts(
        IEnumerable<AcademicScheduleEntry> entries,
        AcademicScheduleEntry edited,
        string? excludeSourceId,
        int maxWeek)
    {
        foreach (var other in entries)
        {
            if (excludeSourceId is { Length: > 0 } && other.SourceId == excludeSourceId) continue;
            if (other.Weekday != edited.Weekday) continue;
            if (other.EndPeriod < edited.StartPeriod || edited.EndPeriod < other.StartPeriod) continue;
            for (var week = 1; week <= maxWeek; week++)
            {
                if (IsVisibleInWeek(other.Weeks, other.PracticeWeeks, week) &&
                    IsVisibleInWeek(edited.Weeks, edited.PracticeWeeks, week))
                    return true;
            }
        }
        return false;
    }

    /// <summary>周次文本解析（对照原版 _parseWeeks）：支持 1-8、1,3,5 与中文标点，返回 null 表示格式错误。</summary>
    public static List<int>? ParseWeeks(string? raw, int maxWeek)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0) return [];
        var normalized = text
            .Replace("周", string.Empty)
            .Replace("，", ",")
            .Replace("、", ",")
            .Replace("；", ",")
            .Replace(";", ",")
            .Replace("～", "-")
            .Replace("~", "-");
        var values = new SortedSet<int>();
        foreach (var part in normalized.Split(','))
        {
            var item = part.Trim();
            if (item.Length == 0) continue;
            var range = System.Text.RegularExpressions.Regex.Match(item, @"^(\d+)\s*-\s*(\d+)$");
            if (range.Success)
            {
                if (!int.TryParse(range.Groups[1].Value, out var begin) ||
                    !int.TryParse(range.Groups[2].Value, out var end)) return null;
                if (begin < 1 || end < begin || end > maxWeek) return null;
                for (var week = begin; week <= end; week++) values.Add(week);
            }
            else
            {
                if (!int.TryParse(item, out var week) || week < 1 || week > maxWeek) return null;
                values.Add(week);
            }
        }
        return values.ToList();
    }

    /// <summary>周次列表 → 规范文本（对照原版 _normalizedWeeksText）：1-8,10。</summary>
    public static string NormalizeWeeksText(IReadOnlyList<int> weeks)
    {
        if (weeks.Count == 0) return string.Empty;
        var sorted = weeks.Distinct().OrderBy(week => week).ToList();
        var ranges = new List<string>();
        var start = sorted[0];
        var previous = start;
        foreach (var week in sorted.Skip(1))
        {
            if (week == previous + 1) { previous = week; continue; }
            ranges.Add(start == previous ? $"{start}" : $"{start}-{previous}");
            start = previous = week;
        }
        ranges.Add(start == previous ? $"{start}" : $"{start}-{previous}");
        return string.Join(",", ranges);
    }
}
