using System.Globalization;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.AcademicExams;

public sealed record ExamEntry(
    string CourseSequence,
    string CourseName,
    string ExamType,
    string ExamDate,
    string Arrangement,
    string Location,
    string Seat,
    string Status,
    string Note)
{
    public bool IsScheduled =>
        !string.IsNullOrWhiteSpace(ExamDate) &&
        !ExamDate.Contains("未安排", StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(Arrangement) &&
        !Arrangement.Contains("未安排", StringComparison.Ordinal);

    public string DisplayName =>
        string.IsNullOrWhiteSpace(CourseName) ? CourseSequence : CourseName;
}

public static partial class ExamTime
{
    private static readonly Regex TimePattern = new(
        @"(\d{1,2}):(\d{2})",
        RegexOptions.CultureInvariant);

    private static readonly Regex RangePattern = new(
        @"\b(\d{1,2}):(\d{2})\s*[-~～—–－至]+\s*(\d{1,2}):(\d{2})\b",
        RegexOptions.CultureInvariant);

    public static DateTime? Start(ExamEntry exam, bool requireExplicitTime = false)
    {
        if (!exam.IsScheduled) return null;
        if (!DateTime.TryParse(
                exam.ExamDate.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out var date))
        {
            return null;
        }

        var match = TimePattern.Match(exam.Arrangement);
        if (!match.Success)
        {
            return requireExplicitTime
                ? null
                : new DateTime(date.Year, date.Month, date.Day);
        }

        if (!int.TryParse(match.Groups[1].Value, out var hour) ||
            !int.TryParse(match.Groups[2].Value, out var minute) ||
            hour > 23 || minute > 59)
        {
            return null;
        }

        return new DateTime(date.Year, date.Month, date.Day, hour, minute, 0);
    }

    public static DateTime End(ExamEntry exam, DateTime start)
    {
        var match = RangePattern.Match(exam.Arrangement);
        if (match.Success &&
            int.TryParse(match.Groups[1].Value, out var endHour) &&
            int.TryParse(match.Groups[2].Value, out var endMinute) &&
            endHour < 24 && endMinute < 60)
        {
            var end = new DateTime(
                start.Year, start.Month, start.Day, endHour, endMinute, 0);
            if (end > start) return end;
        }
        return start.Date.AddDays(1);
    }
}

public enum ExamUrgency
{
    Ongoing,
    WithinWeek,
    Upcoming,
    Completed,
}

public sealed record ExamViewItem(
    ExamEntry Exam,
    ExamUrgency Urgency,
    string? BadgeLabel);

public sealed record ExamSemesterOption(
    string Id,
    string Label,
    bool Selected);

public sealed record ExamBatchOption(
    string Id,
    string Label,
    bool Selected);

public sealed class ExamFetchResult
{
    public List<ExamEntry> Exams { get; init; } = [];
    public List<ExamSemesterOption> Semesters { get; init; } = [];
    public List<ExamBatchOption> Batches { get; init; } = [];
    public string? DefaultSemesterId { get; init; }
}
