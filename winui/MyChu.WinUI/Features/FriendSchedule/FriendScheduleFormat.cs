using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text;
using System.Text.Json;

namespace MyChu_WinUI.Features.FriendSchedule;

/// <summary>与 Flutter 版共享的好友课表文档格式（friend_schedule_format.dart）。</summary>
public static class FriendScheduleLimits
{
    public const int MaxDocumentBytes = 1024 * 1024;
    public const int MaxCourses = 1000;
    public const int MaxPeriods = 11;
    public const int MinMaxWeek = 1;
    public const int MaxMaxWeek = 30;
    public const int MaxSemesterLabelLength = 60;
    public const int MaxSemesterKeyLength = 64;
    public const int MaxCourseNameLength = 100;
    public const int MaxTeacherLength = 100;
    public const int MaxLocationLength = 100;
    public const int MaxFriendNameLength = 40;
    public const int MaxSourceIdLength = 64;
    public const int MaxCourseIdLength = 32;
    public const int MaxFriends = 30;
    public const int MaxSemestersPerFriend = 12;
    public const int MaxTotalSnapshotBytes = 32 * 1024 * 1024;
}

public sealed record FriendSchedulePeriod(int Period, int StartMinute, int EndMinute)
{
    public string StartText => FormatMinute(StartMinute);
    public string EndText => FormatMinute(EndMinute);

    public static string FormatMinute(int minute)
    {
        var m = Math.Clamp(minute, 0, 24 * 60 - 1);
        return $"{m / 60:00}:{m % 60:00}";
    }
}

public sealed record FriendScheduleCalendar(
    DateOnly FirstWeekMonday,
    string Timezone,
    int MaxWeek,
    IReadOnlyList<FriendSchedulePeriod> Periods)
{
    public int PeriodCount => Periods.Count;

    public FriendSchedulePeriod? Period(int number) =>
        number >= 1 && number <= Periods.Count ? Periods[number - 1] : null;

    public DateOnly WeekStart(int week) => FirstWeekMonday.AddDays((week - 1) * 7);

    public int? WeekForDate(DateOnly date)
    {
        var days = date.DayNumber - FirstWeekMonday.DayNumber;
        if (days < 0) return null;
        var week = days / 7 + 1;
        return week > MaxWeek ? null : week;
    }
}

public sealed record FriendScheduleCourse(
    string Id,
    string Name,
    int Weekday,
    int StartPeriod,
    int EndPeriod,
    IReadOnlyList<int> Weeks,
    IReadOnlyList<int> PracticeWeeks,
    string Teacher,
    string Location)
{
    public bool OccursInWeek(int week)
    {
        if (Weeks.Count == 0 && PracticeWeeks.Count == 0) return true;
        return Weeks.Contains(week) || PracticeWeeks.Contains(week);
    }
}

public sealed record FriendScheduleDocument(
    string SourceId,
    DateTimeOffset ExportedAt,
    string SemesterKey,
    string SemesterLabel,
    FriendScheduleCalendar Calendar,
    IReadOnlyList<FriendScheduleCourse> Courses)
{
    public int CourseCount => Courses.Count;
}

/// <summary>好友课表文档编码、排序、摘要与时间格式（对照 friend_schedule_format.dart）。</summary>
public static class FriendScheduleFormat
{
    public const string FormatId = "mychu.schedule";
    public const int SchemaVersion = 1;
    public const string Timezone = "Asia/Shanghai";

    private static readonly JsonSerializerOptions WireOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Encode(FriendScheduleDocument document) =>
        JsonSerializer.Serialize(ToJson(document), WireOptions);

    public static Dictionary<string, object?> ToJson(FriendScheduleDocument document) => new()
    {
        ["format"] = FormatId,
        ["schemaVersion"] = SchemaVersion,
        ["sourceId"] = document.SourceId,
        ["exportedAt"] = FormatInstant(document.ExportedAt),
        ["semesterKey"] = document.SemesterKey,
        ["semesterLabel"] = document.SemesterLabel,
        ["calendar"] = new Dictionary<string, object?>
        {
            ["firstWeekMonday"] = FormatDate(document.Calendar.FirstWeekMonday),
            ["timezone"] = document.Calendar.Timezone,
            ["maxWeek"] = document.Calendar.MaxWeek,
            ["periods"] = document.Calendar.Periods.Select(period => new Dictionary<string, object?>
            {
                ["period"] = period.Period,
                ["start"] = period.StartText,
                ["end"] = period.EndText,
            }).ToList(),
        },
        ["courses"] = document.Courses.Select(course =>
        {
            var map = new Dictionary<string, object?>
            {
                ["id"] = course.Id,
                ["name"] = course.Name,
                ["weekday"] = course.Weekday,
                ["startPeriod"] = course.StartPeriod,
                ["endPeriod"] = course.EndPeriod,
                ["weeks"] = course.Weeks,
            };
            if (course.PracticeWeeks.Count > 0) map["practiceWeeks"] = course.PracticeWeeks;
            if (course.Teacher.Length > 0) map["teacher"] = course.Teacher;
            if (course.Location.Length > 0) map["location"] = course.Location;
            return map;
        }).ToList(),
    };

    public static IReadOnlyList<FriendScheduleCourse> SortCourses(IEnumerable<FriendScheduleCourse> courses) =>
        courses.OrderBy(course => course, CourseContentComparer.Instance).ToList();

    /// <summary>稳定内容摘要（排除随机课程 id 与 sourceId），用于重复检测。</summary>
    public static string ContentDigest(FriendScheduleDocument document)
    {
        var courses = SortCourses(document.Courses);
        var projection = new Dictionary<string, object?>
        {
            ["calendar"] = new Dictionary<string, object?>
            {
                ["firstWeekMonday"] = FormatDate(document.Calendar.FirstWeekMonday),
                ["timezone"] = document.Calendar.Timezone,
                ["maxWeek"] = document.Calendar.MaxWeek,
                ["periods"] = document.Calendar.Periods
                    .Select(period => new[] { period.Period, period.StartMinute, period.EndMinute })
                    .ToList(),
            },
            ["courses"] = courses.Select(course => new object?[]
            {
                course.Name,
                course.Weekday,
                course.StartPeriod,
                course.EndPeriod,
                course.Weeks.OrderBy(week => week).ToList(),
                course.PracticeWeeks.OrderBy(week => week).ToList(),
                course.Teacher,
                course.Location,
            }).ToList(),
        };
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(projection, WireOptions));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private sealed class CourseContentComparer : IComparer<FriendScheduleCourse>
    {
        public static readonly CourseContentComparer Instance = new();

        public int Compare(FriendScheduleCourse? left, FriendScheduleCourse? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left is null) return -1;
            if (right is null) return 1;
            var result = left.Weekday.CompareTo(right.Weekday);
            if (result != 0) return result;
            result = left.StartPeriod.CompareTo(right.StartPeriod);
            if (result != 0) return result;
            result = left.EndPeriod.CompareTo(right.EndPeriod);
            if (result != 0) return result;
            result = string.CompareOrdinal(left.Name, right.Name);
            if (result != 0) return result;
            result = string.CompareOrdinal(left.Teacher, right.Teacher);
            if (result != 0) return result;
            result = string.CompareOrdinal(left.Location, right.Location);
            if (result != 0) return result;
            result = string.CompareOrdinal(string.Join(",", left.Weeks), string.Join(",", right.Weeks));
            if (result != 0) return result;
            return string.CompareOrdinal(
                string.Join(",", left.PracticeWeeks), string.Join(",", right.PracticeWeeks));
        }
    }

    /// <summary>随机不透明 token（base64url，无填充）。</summary>
    public static string RandomToken(int bytes = 16)
    {
        var buffer = RandomNumberGenerator.GetBytes(bytes);
        return Convert.ToBase64String(buffer).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    /// <summary>对照 friendScheduleSemesterKey：清理到线上字符集并截断。</summary>
    public static string SemesterKey(string raw)
    {
        var cleaned = System.Text.RegularExpressions.Regex
            .Replace((raw ?? string.Empty).Trim(), "[^A-Za-z0-9._-]+", "_")
            .Trim('_');
        if (cleaned.Length == 0) return string.Empty;
        return cleaned.Length <= FriendScheduleLimits.MaxSemesterKeyLength
            ? cleaned
            : cleaned[..FriendScheduleLimits.MaxSemesterKeyLength];
    }

    public static string FormatDate(DateOnly value) => value.ToString("yyyy-MM-dd");

    /// <summary>东八区墙上时间带 +08:00 偏移。</summary>
    public static string FormatInstant(DateTimeOffset instant)
    {
        var wall = instant.ToUniversalTime().Add(TimeSpan.FromHours(8));
        return $"{wall:yyyy-MM-ddTHH:mm:ss}+08:00";
    }

    public static string FormatDisplayTime(DateTimeOffset instant)
    {
        var wall = instant.ToUniversalTime().Add(TimeSpan.FromHours(8));
        return $"{wall:yyyy-MM-dd HH:mm}";
    }
}
