using System.Text;
using System.Text.Json;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>对照原版 AcademicScheduleExportDateMappingException。</summary>
public sealed class AcademicScheduleExportException(string message = "课表尚未加载完成，请稍后重试。")
    : Exception(message);

/// <summary>课表导出（对照原版 academic_schedule_export.dart 的 .ics 生成规则）。</summary>
public static class AcademicScheduleExportService
{
    private static readonly (int Start, int End)[] Periods =
    [
        (8 * 60 + 30, 9 * 60 + 15), (9 * 60 + 20, 10 * 60 + 5),
        (10 * 60 + 25, 11 * 60 + 10), (11 * 60 + 15, 12 * 60),
        (14 * 60, 14 * 60 + 45), (14 * 60 + 50, 15 * 60 + 35),
        (15 * 60 + 55, 16 * 60 + 40), (16 * 60 + 45, 17 * 60 + 30),
        (19 * 60, 19 * 60 + 45), (19 * 60 + 50, 20 * 60 + 35),
        (20 * 60 + 40, 21 * 60 + 25),
    ];

    public static string BuildIcs(AcademicSchedule schedule, DateTime? generatedAt = null)
    {
        var stamp = (generatedAt ?? DateTime.UtcNow).ToUniversalTime();
        var entries = schedule.EffectiveEntries();
        var lines = new List<string>
        {
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//MyCHU//Academic Schedule//CN",
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
            "X-WR-CALNAME:" + Escape(string.IsNullOrWhiteSpace(schedule.SemesterLabel)
                ? "我的课表"
                : schedule.SemesterLabel.Trim()),
        };
        for (var week = 1; week <= schedule.MaxWeek; week++)
        {
            var monday = AcademicTermCalendar.DateFor(schedule, week, 1)
                ?? throw new AcademicScheduleExportException();
            var date = monday.ToDateTime(TimeOnly.MinValue);
            foreach (var entry in entries)
            {
                if (!PersonalScheduleRules.IsVisibleInWeek(entry.Weeks, entry.PracticeWeeks, week) ||
                    entry.Weekday is < 1 or > 7)
                {
                    continue;
                }
                if (PeriodRange(entry.StartPeriod, entry.EndPeriod) is not { } range) continue;
                var occurrenceDate = date.AddDays(entry.Weekday - 1);
                var start = occurrenceDate.AddMinutes(range.Start);
                var end = occurrenceDate.AddMinutes(range.End);
                var key = EntryKey(entry).Replace('=', '_');
                var uid = $"{schedule.SemesterId}-{week}-{entry.Weekday}-{entry.StartPeriod}-{key}@mychu";
                var summary = string.IsNullOrWhiteSpace(entry.CourseName) ? "课程" : entry.CourseName.Trim();
                var description = new List<string>();
                if (!string.IsNullOrWhiteSpace(entry.Teacher)) description.Add($"教师：{entry.Teacher.Trim()}");
                if (!string.IsNullOrWhiteSpace(entry.Location)) description.Add($"地点：{entry.Location.Trim()}");
                description.Add($"第{week}周 · 第{entry.StartPeriod}-{entry.EndPeriod}节");
                lines.Add("BEGIN:VEVENT");
                lines.Add("UID:" + Escape(uid));
                lines.Add("DTSTAMP:" + FormatUtc(stamp));
                lines.Add("DTSTART:" + FormatUtc(East8Time.ToInstant(start).UtcDateTime));
                lines.Add("DTEND:" + FormatUtc(East8Time.ToInstant(end).UtcDateTime));
                lines.Add("SUMMARY:" + Escape(summary));
                if (description.Count > 0)
                {
                    lines.Add("DESCRIPTION:" + Escape(string.Join("；", description)));
                }
                if (!string.IsNullOrWhiteSpace(entry.Location))
                {
                    lines.Add("LOCATION:" + Escape(entry.Location.Trim()));
                }
                lines.Add("END:VEVENT");
            }
        }
        lines.Add("END:VCALENDAR");
        return string.Join("\r\n", FoldIcsLines(lines)) + "\r\n";
    }

    public static string ExportBaseName(AcademicSchedule schedule)
    {
        var semester = string.IsNullOrWhiteSpace(schedule.SemesterLabel)
            ? "课表"
            : schedule.SemesterLabel.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(semester.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return $"MyCHU-{safe}-全部周";
    }

    private static (int Start, int End)? PeriodRange(int startPeriod, int endPeriod)
    {
        if (startPeriod < 1 || endPeriod < startPeriod || endPeriod > Periods.Length) return null;
        return (Periods[startPeriod - 1].Start, Periods[endPeriod - 1].End);
    }

    private static string EntryKey(AcademicScheduleEntry entry)
    {
        var sourceId = (entry.SourceId ?? string.Empty).Trim();
        object[] identity;
        if (sourceId.Length > 0)
        {
            identity = ["source", sourceId];
        }
        else
        {
            identity =
            [
                "fallback",
                (entry.CourseSequence ?? string.Empty).Trim(),
                (entry.CourseCode ?? string.Empty).Trim(),
                (entry.CourseName ?? string.Empty).Trim(),
                (entry.Teacher ?? string.Empty).Trim(),
                (entry.Location ?? string.Empty).Trim(),
                entry.Weekday,
                entry.StartPeriod,
                entry.EndPeriod,
                entry.Weeks.OrderBy(week => week).ToList(),
                entry.PracticeWeeks.OrderBy(week => week).ToList(),
            ];
        }
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(identity)))
            .Replace('+', '-').Replace('/', '_');
        return encoded;
    }

    private static string FormatUtc(DateTime value) =>
        value.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static string Escape(string value) => value
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n")
        .Replace("\r", "\\n");

    /// <summary>按 RFC 5545 的 75 字节上限折行（UTF-8 计字节，续行以空格开头）。</summary>
    private static List<string> FoldIcsLines(IEnumerable<string> lines)
    {
        var folded = new List<string>();
        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                folded.Add(string.Empty);
                continue;
            }
            var remaining = line;
            var firstLine = true;
            while (remaining.Length > 0)
            {
                var contentLimit = firstLine ? 75 : 74;
                var prefixBytes = firstLine ? 0 : 1;
                var segment = Utf8Prefix(remaining, contentLimit - prefixBytes, out var codeUnits);
                folded.Add((firstLine ? string.Empty : " ") + remaining[..codeUnits]);
                remaining = remaining[codeUnits..];
                firstLine = false;
            }
        }
        return folded;
    }

    private static string Utf8Prefix(string value, int maxBytes, out int codeUnits)
    {
        var bytes = 0;
        var units = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var runeBytes = rune.Utf8SequenceLength;
            if (bytes + runeBytes > maxBytes) break;
            bytes += runeBytes;
            units += rune.Utf16SequenceLength;
        }
        if (units == 0) units = 1;
        codeUnits = units;
        return value[..units];
    }
}
