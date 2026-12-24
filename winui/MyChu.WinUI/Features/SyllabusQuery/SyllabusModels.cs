using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.SyllabusQuery;

public sealed record SyllabusSemesterOption(string Id, string Label, bool Selected);

public sealed record SyllabusSearchFilters(
    string LessonNo = "",
    string CourseCode = "",
    string CourseName = "",
    string CourseTypeName = "",
    string TeachClassName = "",
    string TeacherName = "");

public sealed record SyllabusScheduleEntry(
    string Teachers,
    string WeekdayLabel,
    string PeriodText,
    string WeeksText,
    string Location,
    string RawText);

public sealed record SyllabusCourseRow(
    string LessonId,
    string CourseSequence,
    string CourseCode,
    string CourseName,
    string Category,
    string TeachClass,
    string Teachers,
    string ActualCount,
    string LimitCount,
    string Credits,
    string PeriodPerWeek,
    string WeekState,
    string Language,
    string Campus,
    IReadOnlyList<SyllabusScheduleEntry> ScheduleEntries);

public sealed record SyllabusPageData(
    int PageNo,
    int PageSize,
    int Total,
    bool HasMore,
    IReadOnlyList<SyllabusCourseRow> Rows);

public sealed class SyllabusQueryException : Exception
{
    public SyllabusQueryException(string message) : base(message)
    {
    }
}

public sealed class SyllabusAuthException : Exception
{
    public SyllabusAuthException() : base("教务系统登录状态已失效，请重新登录后重试。")
    {
    }
}

/// <summary>Port of the Flutter syllabus HTML parser (undergraduate + calendar).</summary>
public static class SyllabusParser
{
    private static readonly Regex DefaultSemesterPattern =
        new(@"value\s*:\s*[""']?([0-9]+)[""']?", RegexOptions.Compiled);
    private static readonly Regex CalendarIdPattern =
        new(@"semesterId\s*:\s*[""']?([0-9]+)[""']?", RegexOptions.Compiled);
    private static readonly Regex YearIndexPattern =
        new(@"yearIndex\s*:\s*[""']?([0-9]+)[""']?", RegexOptions.Compiled);
    private static readonly Regex TermIndexPattern =
        new(@"termIndex\s*:\s*[""']?([0-9]+)[""']?", RegexOptions.Compiled);
    private static readonly Regex CalendarEntryPattern =
        new(@"\{id:\s*([0-9]+)\s*,\s*schoolYear:\s*([^,}]+)\s*,\s*name:\s*([^,}]+)\s*\}", RegexOptions.Compiled);
    private static readonly Regex PageInfoPattern =
        new(@"pageInfo\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)", RegexOptions.Compiled);
    private static readonly Regex ContentsPattern =
        new(@"contents\['([^']+)'\]='([^']*)'", RegexOptions.Compiled);
    private static readonly Regex BrPattern =
        new(@"<br\s*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TagPattern =
        new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WeekdayPattern =
        new(@"星期[一二三四五六日天]", RegexOptions.Compiled);
    private static readonly Regex PeriodPattern =
        new(@"\d{1,2}-\d{1,2}", RegexOptions.Compiled);
    private static readonly Regex WeeksPattern =
        new(@"\[([^\]]+)\]", RegexOptions.Compiled);
    private static readonly Regex PlaceCodePattern =
        new(@"(?<![A-Za-z0-9])([A-Za-z]{1,8}(?:[\s_-]*\d){1,10})(?![A-Za-z0-9])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex YearLabelPattern =
        new(@"(?<!\d)(\d{4})(?:\s*[-－—–]\s*\d{4})?", RegexOptions.Compiled);
    private static readonly Regex TermNumberPattern =
        new(@"(?:第\s*)?([0-9]+|[一二三四五六七八九十])\s*学期", RegexOptions.Compiled);

    private static readonly string[] LocationKeywords =
    [
        "教学楼", "实验楼", "图书馆", "明远", "修远", "鸿远", "北院", "教室", "楼", "实验室",
    ];

    private static readonly string[] HeaderFields =
    [
        "课程序号", "课程代码", "课程名称", "课程类别", "教学班", "教师", "实际", "上限", "学分", "学时/周", "起止周",
    ];

    public static string? SyllabusSemesterTagId(string html)
    {
        var match = Regex.Match(html,
            @"<input[^>]*class\s*=\s*[""'][^""']*\bcalendar-text\b[^""']*[""'][^>]*>",
            RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var idMatch = Regex.Match(match.Value, @"id\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        return idMatch.Success ? idMatch.Groups[1].Value : null;
    }

    public static string SyllabusDefaultSemester(string html)
    {
        var match = DefaultSemesterPattern.Match(html);
        return match.Success ? match.Groups[1].Value : "";
    }

    public static List<SyllabusSemesterOption> ParseSemesterCalendar(string text, string? fallbackSelectedId)
    {
        var selected = CalendarIdPattern.Match(text) is { Success: true } m1 ? m1.Groups[1].Value : "";
        if (selected.Length == 0)
        {
            var yearIndex = YearIndexPattern.Match(text) is { Success: true } y1 ? y1.Groups[1].Value : "";
            var termIndexText = TermIndexPattern.Match(text) is { Success: true } t1 ? t1.Groups[1].Value : "";
            if (yearIndex.Length > 0 && int.TryParse(termIndexText, out var termIndex) && termIndex >= 0)
            {
                var yearGroupMatch = Regex.Match(text, $"y{yearIndex}\\s*:\\s*\\[([^\\]]*)\\]");
                if (yearGroupMatch.Success)
                {
                    var entries = CalendarEntryPattern.Matches(yearGroupMatch.Groups[1].Value);
                    if (termIndex < entries.Count)
                        selected = entries[termIndex].Groups[1].Value;
                }
            }
        }
        if (selected.Length == 0 && !string.IsNullOrWhiteSpace(fallbackSelectedId))
            selected = fallbackSelectedId!.Trim();

        var options = new List<SyllabusSemesterOption>();
        foreach (Match match in CalendarEntryPattern.Matches(text))
        {
            var id = match.Groups[1].Value;
            var schoolYear = match.Groups[2].Value.Replace("\"", "").Replace("'", "").Trim();
            var name = match.Groups[3].Value.Replace("\"", "").Replace("'", "").Trim();
            if (id.Length == 0 || schoolYear.Length == 0 || name.Length == 0) continue;
            options.Add(new SyllabusSemesterOption(id, $"{schoolYear} 学年{name} 学期", id == selected));
        }
        return options;
    }

    /// <summary>Port of academicSemestersNewestFirst: starting year desc, term desc, label desc, id desc.</summary>
    public static List<SyllabusSemesterOption> SortNewestFirst(IEnumerable<SyllabusSemesterOption> options)
    {
        var result = options.ToList();
        result.Sort((left, right) =>
        {
            var leftYear = SemesterYear(left.Label);
            var rightYear = SemesterYear(right.Label);
            if (leftYear is not null || rightYear is not null)
            {
                if (leftYear is null) return 1;
                if (rightYear is null) return -1;
                var yearOrder = rightYear.Value.CompareTo(leftYear.Value);
                if (yearOrder != 0) return yearOrder;
            }
            var leftTerm = SemesterTerm(left.Label);
            var rightTerm = SemesterTerm(right.Label);
            if (leftTerm is not null || rightTerm is not null)
            {
                if (leftTerm is null) return 1;
                if (rightTerm is null) return -1;
                var termOrder = rightTerm.Value.CompareTo(leftTerm.Value);
                if (termOrder != 0) return termOrder;
            }
            var labelOrder = string.CompareOrdinal(right.Label, left.Label);
            return labelOrder != 0 ? labelOrder : string.CompareOrdinal(right.Id, left.Id);
        });
        return result;
    }

    private static int? SemesterYear(string label)
    {
        var match = YearLabelPattern.Match(label);
        return match.Success && int.TryParse(match.Groups[1].Value, out var year) ? year : null;
    }

    private static int? SemesterTerm(string label)
    {
        if (Regex.IsMatch(label, @"秋(?:季)?学期")) return 1;
        if (Regex.IsMatch(label, @"春(?:季)?学期")) return 2;
        var match = TermNumberPattern.Match(label);
        if (!match.Success) return null;
        var value = match.Groups[1].Value;
        if (int.TryParse(value, out var number)) return number;
        return value switch
        {
            "一" => 1,
            "二" => 2,
            "三" => 3,
            "四" => 4,
            "五" => 5,
            "六" => 6,
            "七" => 7,
            "八" => 8,
            "九" => 9,
            "十" => 10,
            _ => null,
        };
    }

    public static SyllabusPageData ParseSearchPage(string text, IReadOnlyList<SyllabusRawTable> tables)
    {
        var table = tables.FirstOrDefault(candidate => FindHeaderRow(candidate) is not null);
        if (table is null)
        {
            if (text.Contains("统一身份认证", StringComparison.Ordinal) ||
                text.Contains("authserver", StringComparison.OrdinalIgnoreCase))
                throw new SyllabusAuthException();
            throw new SyllabusQueryException("未找到排课查询结果");
        }
        var headers = FindHeaderRow(table)!;

        var pageNo = 1;
        var pageSize = 20;
        var total = 0;
        var pageInfo = PageInfoPattern.Match(text);
        if (pageInfo.Success)
        {
            pageNo = int.Parse(pageInfo.Groups[1].Value);
            pageSize = int.Parse(pageInfo.Groups[2].Value);
            total = int.Parse(pageInfo.Groups[3].Value);
        }

        var contents = new Dictionary<string, List<SyllabusScheduleEntry>>(StringComparer.Ordinal);
        foreach (Match match in ContentsPattern.Matches(text))
        {
            var lessonId = match.Groups[1].Value;
            if (lessonId.Length == 0) continue;
            contents[lessonId] = ParseScheduleEntries(match.Groups[2].Value);
        }

        var rows = new List<SyllabusCourseRow>();
        foreach (var row in table.Rows)
        {
            if (row.LessonId.Length == 0 || row.Cells.Count <= 1) continue;
            var data = RowData(headers, row.Cells.Skip(1).ToList());
            var sequence = data.GetValueOrDefault("课程序号", "");
            var name = data.GetValueOrDefault("课程名称", "");
            if (sequence.Length == 0 && name.Length == 0) continue;
            rows.Add(new SyllabusCourseRow(
                row.LessonId,
                sequence,
                data.GetValueOrDefault("课程代码", ""),
                name,
                data.GetValueOrDefault("课程类别", ""),
                data.GetValueOrDefault("教学班", ""),
                data.GetValueOrDefault("教师", ""),
                data.GetValueOrDefault("实际", ""),
                data.GetValueOrDefault("上限", ""),
                data.GetValueOrDefault("学分", ""),
                data.GetValueOrDefault("学时/周", ""),
                data.GetValueOrDefault("起止周", ""),
                "",
                "",
                contents.GetValueOrDefault(row.LessonId) ?? []));
        }
        return new SyllabusPageData(pageNo, pageSize, total, pageNo * pageSize < total, rows);
    }

    private static List<string>? FindHeaderRow(SyllabusRawTable table)
    {
        foreach (var row in table.Rows)
        {
            if (HeaderFields.All(field => row.Cells.Contains(field))) return row.Cells;
        }
        return null;
    }

    private static Dictionary<string, string> RowData(IReadOnlyList<string> headers, IReadOnlyList<string> values)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < headers.Count; index++)
            data[headers[index]] = index < values.Count ? values[index] : string.Empty;
        return data;
    }

    private static List<SyllabusScheduleEntry> ParseScheduleEntries(string raw)
    {
        var normalized = BrPattern.Replace(raw, "\n");
        normalized = TagPattern.Replace(normalized, "");
        normalized = normalized.Replace("&nbsp;", " ");
        var entries = new List<SyllabusScheduleEntry>();
        foreach (var line in normalized.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            entries.Add(ParseScheduleEntry(trimmed));
        }
        return entries;
    }

    private static SyllabusScheduleEntry ParseScheduleEntry(string line)
    {
        var weekdayMatch = WeekdayPattern.Match(line);
        var weekdayLabel = weekdayMatch.Success ? weekdayMatch.Value : "";
        var periodMatch = PeriodPattern.Match(line);
        var periodText = periodMatch.Success ? periodMatch.Value : "";
        var weeksMatch = WeeksPattern.Match(line);
        var weeksText = weeksMatch.Success ? weeksMatch.Groups[1].Value.Trim() : "";
        var teachers = "";
        if (weekdayLabel.Length > 0)
            teachers = line.Split(weekdayLabel)[0].Trim();
        return new SyllabusScheduleEntry(teachers, weekdayLabel, periodText, weeksText,
            ExtractLocation(line) ?? "", line);
    }

    /// <summary>Port of AcademicSchedulePlace.extractLocation.</summary>
    public static string? ExtractLocation(string description)
    {
        var trimmed = description.Trim();
        if (trimmed.Length == 0) return null;
        var lines = trimmed.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        if (lines.Count == 0) return null;
        for (var index = lines.Count - 1; index >= 0; index--)
        {
            if (LocationKeywords.Any(keyword => lines[index].Contains(keyword, StringComparison.Ordinal)))
                return lines[index];
        }
        for (var index = lines.Count - 1; index >= 0; index--)
        {
            if (PlaceCodePattern.IsMatch(lines[index])) return lines[index];
        }
        return null;
    }
}

public sealed class SyllabusRawTable
{
    public List<SyllabusRawRow> Rows { get; set; } = [];
}

public sealed class SyllabusRawRow
{
    public List<string> Cells { get; set; } = [];
    public string LessonId { get; set; } = string.Empty;
}
