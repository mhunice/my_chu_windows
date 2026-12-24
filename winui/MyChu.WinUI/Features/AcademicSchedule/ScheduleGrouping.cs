namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>同一星期、节次相连重叠的课程合并块（对照原版 AcademicScheduleCellGroup / groupScheduleEntriesByOverlap）。</summary>
public sealed record ScheduleCellGroup(
    int Weekday,
    int StartPeriod,
    int EndPeriod,
    IReadOnlyList<AcademicScheduleEntry> Entries);

public static class ScheduleGrouping
{
    /// <summary>对照原版 mergeScheduleEntries：同课程（代码，否则名称）+ 同星期 + 同节次的条目合并为一条，周次取并集。</summary>
    public static List<AcademicScheduleEntry> Merge(IEnumerable<AcademicScheduleEntry> entries)
    {
        var groups = new Dictionary<string, List<AcademicScheduleEntry>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var courseKey = !string.IsNullOrWhiteSpace(entry.CourseCode)
                ? entry.CourseCode.Trim()
                : entry.CourseName.Trim();
            var key = $"{courseKey}|{entry.Weekday}|{entry.StartPeriod}|{entry.EndPeriod}";
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
            }
            list.Add(entry);
        }
        var merged = new List<AcademicScheduleEntry>();
        foreach (var group in groups.Values)
        {
            if (group.Count == 1)
            {
                merged.Add(group[0]);
                continue;
            }
            var sorted = group.OrderBy(FirstWeek).ToList();
            var allWeeks = sorted.SelectMany(entry => entry.Weeks).Distinct().OrderBy(week => week).ToList();
            var allPracticeWeeks = sorted.SelectMany(entry => entry.PracticeWeeks)
                .Distinct().OrderBy(week => week).ToList();
            var locations = sorted.Select(entry => entry.Location.Trim())
                .Where(location => location.Length > 0).Distinct().ToList();
            var weeksTexts = sorted.Select(entry => entry.WeeksText.Trim())
                .Where(text => text.Length > 0).Distinct().ToList();
            var primary = sorted[0];
            merged.Add(primary with
            {
                Location = string.Join(" / ", locations),
                WeeksText = string.Join("、", weeksTexts),
                Weeks = allWeeks,
                PracticeWeeks = allPracticeWeeks,
            });
        }
        return merged;
    }

    private static int FirstWeek(AcademicScheduleEntry entry) =>
        entry.Weeks.Count > 0
            ? entry.Weeks[0]
            : entry.PracticeWeeks.Count > 0
                ? entry.PracticeWeeks[0]
                : 0;

    public static List<ScheduleCellGroup> GroupByOverlap(IEnumerable<AcademicScheduleEntry> entries)
    {
        var result = new List<ScheduleCellGroup>();
        foreach (var day in entries.GroupBy(entry => entry.Weekday).OrderBy(group => group.Key))
        {
            var sorted = day
                .OrderBy(entry => entry.StartPeriod)
                .ThenBy(entry => entry.EndPeriod)
                .ThenBy(entry => entry.CourseName, StringComparer.Ordinal)
                .ToList();
            var cluster = new List<AcademicScheduleEntry>();
            var start = 0;
            var end = -1;

            void Flush()
            {
                if (cluster.Count == 0) return;
                result.Add(new ScheduleCellGroup(day.Key, start, end, cluster.ToList()));
                cluster.Clear();
                start = 0;
                end = -1;
            }

            foreach (var entry in sorted)
            {
                if (cluster.Count > 0 && entry.StartPeriod > end) Flush();
                if (cluster.Count == 0) start = entry.StartPeriod;
                cluster.Add(entry);
                if (entry.EndPeriod > end) end = entry.EndPeriod;
            }
            Flush();
        }
        return result;
    }

    /// <summary>同一课程同格的全部来源（授课安排），对照原版 read-only 详情里的“授课安排”。</summary>
    public static List<(string Teacher, string WeeksText, string Location)> DistinctSources(
        IEnumerable<AcademicScheduleEntry> entries, AcademicScheduleEntry entry)
    {
        var list = new List<(string Teacher, string WeeksText, string Location)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var other in entries)
        {
            if (other.Weekday != entry.Weekday || other.StartPeriod != entry.StartPeriod ||
                other.EndPeriod != entry.EndPeriod) continue;
            var sameCourse = !string.IsNullOrWhiteSpace(entry.CourseCode) && !string.IsNullOrWhiteSpace(other.CourseCode)
                ? string.Equals(entry.CourseCode.Trim(), other.CourseCode.Trim(), StringComparison.OrdinalIgnoreCase)
                : string.Equals(entry.CourseName.Trim(), other.CourseName.Trim(), StringComparison.Ordinal);
            if (!sameCourse) continue;
            var item = (other.Teacher.Trim(), other.WeeksText.Trim(), other.Location.Trim());
            if (seen.Add($"{item.Item1}|{item.Item2}|{item.Item3}")) list.Add(item);
        }
        return list;
    }

    /// <summary>冲突组内课程的选择键（优先用 SourceId，缺失时按内容生成稳定键）。</summary>
    public static string EntryKey(AcademicScheduleEntry entry) =>
        !string.IsNullOrWhiteSpace(entry.SourceId)
            ? entry.SourceId
            : $"{entry.CourseName}|{entry.Weekday}|{entry.StartPeriod}|{entry.EndPeriod}|" +
              $"{string.Join(",", entry.Weeks)}|{string.Join(",", entry.PracticeWeeks)}";

    /// <summary>冲突组的选择记忆键：星期|起节|止节|排序后的课程键。</summary>
    public static string GroupKey(ScheduleCellGroup group) =>
        $"{group.Weekday}|{group.StartPeriod}|{group.EndPeriod}|" +
        string.Join("|", group.Entries.Select(EntryKey).OrderBy(key => key, StringComparer.Ordinal));
}
