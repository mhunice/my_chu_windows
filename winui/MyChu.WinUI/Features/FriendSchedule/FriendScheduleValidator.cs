using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.FriendSchedule;

public enum FriendScheduleRejectionKind
{
    TooLarge,
    NotUtf8,
    MalformedJson,
    UnsupportedFormat,
    UnsupportedVersion,
    InvalidSourceId,
    InvalidText,
    InvalidExportedAt,
    InvalidSemester,
    InvalidCalendar,
    InvalidCourse,
    DuplicateCourseId,
    TooManyCourses,
}

public sealed record FriendScheduleValidation(
    FriendScheduleDocument? Document,
    FriendScheduleRejectionKind? Rejection,
    string? Detail)
{
    public bool IsValid => Document is not null;

    public static FriendScheduleValidation Valid(FriendScheduleDocument document) => new(document, null, null);

    public static FriendScheduleValidation Invalid(FriendScheduleRejectionKind kind, string detail) =>
        new(null, kind, detail);
}

/// <summary>好友课表文档校验（对照 friend_schedule_validator.dart）。</summary>
public static class FriendScheduleValidator
{
    private static readonly Regex ControlCharacters = new("[\u0000-\u001F\u007F]", RegexOptions.Compiled);
    private static readonly Regex DatePattern = new(@"^(\d{4})-(\d{2})-(\d{2})$", RegexOptions.Compiled);
    private static readonly Regex InstantPattern = new(
        @"^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.(\d{1,6}))?(Z|[+-]\d{2}:\d{2})$",
        RegexOptions.Compiled);
    private static readonly Regex ClockPattern = new(@"^([01]\d|2[0-3]):([0-5]\d)$", RegexOptions.Compiled);
    private static readonly Regex TokenPattern = new(@"^[A-Za-z0-9_-]+$", RegexOptions.Compiled);
    private static readonly Regex SemesterKeyPattern = new(@"^[A-Za-z0-9._-]+$", RegexOptions.Compiled);

    private sealed class Reject(FriendScheduleRejectionKind kind, string detail) : Exception(detail)
    {
        public FriendScheduleRejectionKind Kind { get; } = kind;
        public string Detail { get; } = detail;
    }

    public static FriendScheduleValidation ValidateBytes(byte[] bytes)
    {
        if (bytes.Length > FriendScheduleLimits.MaxDocumentBytes)
        {
            return FriendScheduleValidation.Invalid(
                FriendScheduleRejectionKind.TooLarge, $"bytes={FriendScheduleLimits.MaxDocumentBytes}+");
        }
        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
        }
        catch
        {
            return FriendScheduleValidation.Invalid(FriendScheduleRejectionKind.NotUtf8, "invalid utf8");
        }
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            return FriendScheduleValidation.Invalid(FriendScheduleRejectionKind.MalformedJson, "bom");
        }
        try
        {
            using var document = JsonDocument.Parse(text);
            return ValidateJson(document.RootElement);
        }
        catch (JsonException)
        {
            return FriendScheduleValidation.Invalid(FriendScheduleRejectionKind.MalformedJson, "invalid json");
        }
    }

    public static FriendScheduleValidation ValidateJson(JsonElement json)
    {
        try
        {
            return FriendScheduleValidation.Valid(ReadDocument(json));
        }
        catch (Reject reject)
        {
            return FriendScheduleValidation.Invalid(reject.Kind, reject.Detail);
        }
    }

    private static FriendScheduleDocument ReadDocument(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw new Reject(FriendScheduleRejectionKind.MalformedJson, "root");
        if (!json.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String ||
            format.GetString() != FriendScheduleFormat.FormatId)
        {
            throw new Reject(FriendScheduleRejectionKind.UnsupportedFormat, "format");
        }
        if (!json.TryGetProperty("schemaVersion", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var versionNumber))
        {
            throw new Reject(FriendScheduleRejectionKind.UnsupportedVersion, "schemaVersion type");
        }
        if (versionNumber != FriendScheduleFormat.SchemaVersion)
        {
            throw new Reject(FriendScheduleRejectionKind.UnsupportedVersion, $"schemaVersion={versionNumber}");
        }
        var sourceId = RequiredToken(json, "sourceId", FriendScheduleLimits.MaxSourceIdLength);
        var exportedAt = RequiredInstant(json, "exportedAt");
        var semesterKey = RequiredSemesterKey(json, "semesterKey");
        var semesterLabel = RequiredText(json, "semesterLabel", FriendScheduleLimits.MaxSemesterLabelLength);
        var calendar = ReadCalendar(json, "calendar");
        var courses = ReadCourses(json, calendar);
        return new FriendScheduleDocument(
            sourceId, exportedAt, semesterKey, semesterLabel, calendar,
            FriendScheduleFormat.SortCourses(courses));
    }

    private static FriendScheduleCalendar ReadCalendar(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var raw) || raw.ValueKind != JsonValueKind.Object)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "calendar type");
        }
        var firstWeekMonday = RequiredDate(raw, "firstWeekMonday");
        if (firstWeekMonday.DayOfWeek != DayOfWeek.Monday)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "firstWeekMonday not monday");
        }
        if (!raw.TryGetProperty("timezone", out var timezone) || timezone.ValueKind != JsonValueKind.String ||
            timezone.GetString() != FriendScheduleFormat.Timezone)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "timezone");
        }
        if (!raw.TryGetProperty("maxWeek", out var maxWeekValue) ||
            maxWeekValue.ValueKind != JsonValueKind.Number || !maxWeekValue.TryGetInt32(out var maxWeek) ||
            maxWeek < FriendScheduleLimits.MinMaxWeek || maxWeek > FriendScheduleLimits.MaxMaxWeek)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "maxWeek");
        }
        if (!raw.TryGetProperty("periods", out var rawPeriods) || rawPeriods.ValueKind != JsonValueKind.Array)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "periods length");
        }
        var periodCount = rawPeriods.GetArrayLength();
        if (periodCount == 0 || periodCount > FriendScheduleLimits.MaxPeriods)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "periods length");
        }
        var periods = new List<FriendSchedulePeriod>();
        var index = 0;
        foreach (var entry in rawPeriods.EnumerateArray())
        {
            index++;
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "period type");
            }
            if (!entry.TryGetProperty("period", out var periodValue) ||
                periodValue.ValueKind != JsonValueKind.Number || !periodValue.TryGetInt32(out var period) ||
                period != index)
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "period order");
            }
            var start = RequiredClock(entry, "start");
            var end = RequiredClock(entry, "end");
            if (start >= end) throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "period range");
            if (periods.Count > 0 && start < periods[^1].EndMinute)
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "period overlap");
            }
            periods.Add(new FriendSchedulePeriod(period, start, end));
        }
        return new FriendScheduleCalendar(firstWeekMonday, FriendScheduleFormat.Timezone, maxWeek, periods);
    }

    private static List<FriendScheduleCourse> ReadCourses(JsonElement parent, FriendScheduleCalendar calendar)
    {
        if (!parent.TryGetProperty("courses", out var raw) || raw.ValueKind != JsonValueKind.Array)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "courses type");
        }
        if (raw.GetArrayLength() > FriendScheduleLimits.MaxCourses)
        {
            throw new Reject(FriendScheduleRejectionKind.TooManyCourses, "courses length");
        }
        var courses = new List<FriendScheduleCourse>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in raw.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "course type");
            }
            var id = RequiredToken(entry, "id", FriendScheduleLimits.MaxCourseIdLength);
            if (!ids.Add(id)) throw new Reject(FriendScheduleRejectionKind.DuplicateCourseId, "course.id");
            var name = RequiredText(entry, "name", FriendScheduleLimits.MaxCourseNameLength);
            if (!entry.TryGetProperty("weekday", out var weekdayValue) ||
                weekdayValue.ValueKind != JsonValueKind.Number || !weekdayValue.TryGetInt32(out var weekday) ||
                weekday < 1 || weekday > 7)
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "course.weekday");
            }
            if (!entry.TryGetProperty("startPeriod", out var startValue) ||
                startValue.ValueKind != JsonValueKind.Number || !startValue.TryGetInt32(out var startPeriod) ||
                !entry.TryGetProperty("endPeriod", out var endValue) ||
                endValue.ValueKind != JsonValueKind.Number || !endValue.TryGetInt32(out var endPeriod) ||
                startPeriod < 1 || endPeriod > calendar.PeriodCount || endPeriod < startPeriod)
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "course.periods");
            }
            var weeks = ReadWeekList(entry, "weeks", calendar.MaxWeek, required: true);
            var practiceWeeks = ReadWeekList(entry, "practiceWeeks", calendar.MaxWeek, required: false);
            var teacher = OptionalText(entry, "teacher", FriendScheduleLimits.MaxTeacherLength);
            var location = OptionalText(entry, "location", FriendScheduleLimits.MaxLocationLength);
            courses.Add(new FriendScheduleCourse(
                id, name, weekday, startPeriod, endPeriod, weeks, practiceWeeks, teacher, location));
        }
        return courses;
    }

    private static List<int> ReadWeekList(JsonElement parent, string name, int maxWeek, bool required)
    {
        if (!parent.TryGetProperty(name, out var raw) || raw.ValueKind == JsonValueKind.Null)
        {
            if (required) throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "course.weeks missing");
            return [];
        }
        if (raw.ValueKind != JsonValueKind.Array)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "course.weeks type");
        }
        var seen = new HashSet<int>();
        var weeks = new List<int>();
        foreach (var value in raw.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var week) ||
                week < 1 || week > maxWeek)
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "course.weeks value");
            }
            if (!seen.Add(week))
            {
                throw new Reject(FriendScheduleRejectionKind.InvalidCourse, "course.weeks duplicate");
            }
            weeks.Add(week);
        }
        weeks.Sort();
        return weeks;
    }

    private static string RequiredToken(JsonElement parent, string name, int maxLength)
    {
        if (!parent.TryGetProperty(name, out var raw) || raw.ValueKind != JsonValueKind.String)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidSourceId, name);
        }
        var value = (raw.GetString() ?? string.Empty).Trim();
        if (value.Length == 0 || value.Length > maxLength || !TokenPattern.IsMatch(value))
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidSourceId, name);
        }
        return value;
    }

    private static string RequiredSemesterKey(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var raw) || raw.ValueKind != JsonValueKind.String)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidSemester, name);
        }
        var value = (raw.GetString() ?? string.Empty).Trim();
        if (value.Length == 0 || value.Length > FriendScheduleLimits.MaxSemesterKeyLength ||
            !SemesterKeyPattern.IsMatch(value))
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidSemester, name);
        }
        return value;
    }

    private static string RequiredText(JsonElement parent, string name, int maxLength)
    {
        var value = OptionalText(parent, name, maxLength);
        if (value.Length == 0) throw new Reject(FriendScheduleRejectionKind.InvalidText, name);
        return value;
    }

    private static string OptionalText(JsonElement parent, string name, int maxLength)
    {
        if (!parent.TryGetProperty(name, out var raw) || raw.ValueKind == JsonValueKind.Null) return string.Empty;
        if (raw.ValueKind != JsonValueKind.String)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidText, name);
        }
        var value = (raw.GetString() ?? string.Empty).Trim();
        if (value.Length == 0) return string.Empty;
        if (CountRunes(value) > maxLength)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidText, name);
        }
        if (ControlCharacters.IsMatch(value))
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidText, name);
        }
        return value;
    }

    private static int CountRunes(string value)
    {
        var count = 0;
        foreach (var _ in value.EnumerateRunes()) count++;
        return count;
    }

    private static DateOnly RequiredDate(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var raw) || raw.ValueKind != JsonValueKind.String)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "date type");
        }
        var text = raw.GetString() ?? string.Empty;
        var match = DatePattern.Match(text);
        if (!match.Success) throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "date format");
        if (!int.TryParse(match.Groups[1].Value, out var year) ||
            !int.TryParse(match.Groups[2].Value, out var month) ||
            !int.TryParse(match.Groups[3].Value, out var day) ||
            !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "date overflow");
        }
        return date;
    }

    private static DateTimeOffset RequiredInstant(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var raw) || raw.ValueKind != JsonValueKind.String)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidExportedAt, "instant type");
        }
        var text = raw.GetString() ?? string.Empty;
        if (!InstantPattern.IsMatch(text) ||
            !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var instant))
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidExportedAt, "instant format");
        }
        return instant;
    }

    private static int RequiredClock(JsonElement parent, string name)
    {
        var raw = parent.TryGetProperty(name, out var value) ? value : default;
        if (raw.ValueKind != JsonValueKind.String)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "period clock");
        }
        var match = ClockPattern.Match(raw.GetString() ?? string.Empty);
        if (!match.Success)
        {
            throw new Reject(FriendScheduleRejectionKind.InvalidCalendar, "period clock");
        }
        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 60 +
               int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
    }
}
