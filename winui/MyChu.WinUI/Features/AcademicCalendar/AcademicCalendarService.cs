using System.Globalization;
using System.Text;
using System.Text.Json;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.AcademicCalendar;

public sealed record CalendarTerm(
    string AcademicYear,
    int Semester,
    string Description,
    DateTime? StartDate,
    string? Color)
{
    public string Id => $"{AcademicYear}.{Semester}";
    public string Label => $"{DisplayAcademicYear(AcademicYear)}学年第{Semester}学期";

    public static string DisplayAcademicYear(string value)
    {
        if (value.Length == 4 && int.TryParse(value, out var year))
        {
            return $"{year - 1}-{year}";
        }
        return value;
    }
}

public sealed record CalendarWeek(
    int Week,
    DateTime StartDate,
    DateTime EndDate,
    bool IsHoliday,
    string Event,
    string? EventColor)
{
    public bool Contains(DateTime date)
    {
        var day = date.Date;
        return day >= StartDate && day <= EndDate;
    }
}

public sealed record CalendarEvent(
    DateTime Date,
    string Title,
    string? Color,
    bool IsCommonHoliday,
    int SourceType)
{
    public bool IsSpecial => !IsCommonHoliday;
}

public sealed record CalendarData(
    CalendarTerm Term,
    List<CalendarWeek> Weeks,
    List<CalendarEvent> Events)
{
    public CalendarWeek? WeekFor(DateTime date)
    {
        var day = date.Date;
        return Weeks.FirstOrDefault(week => week.Contains(day));
    }
}

/// <summary>
/// Port of the academic calendar service over the mobile-campus APIs
/// (`getXnXq.do` for the term directory and `getSchoolTime.do` for weeks).
/// </summary>
public sealed class AcademicCalendarService
{
    private const string TermsUri =
        "https://app.chd.edu.cn/oaCampus/sc/getXnXq.do";
    private const string DataUri =
        "https://app.chd.edu.cn/oaCampus/sc/getSchoolTime.do";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
    };

    public async Task<List<CalendarTerm>> FetchTermsAsync(
        CancellationToken cancellationToken)
    {
        var decoded = await PostAsync(TermsUri, [], cancellationToken);
        if (!decoded.TryGetValue("xnXqList", out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
        {
            throw new MobileCampusApiException("校历学期列表格式异常");
        }
        var terms = new List<CalendarTerm>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                throw new MobileCampusApiException("校历学期条目格式异常");
            }
            var academicYear = GetPlain(row, "xn");
            var semester = GetInt(row, "xq");
            if (academicYear.Length == 0 || semester < 1)
            {
                throw new MobileCampusApiException("校历学期字段缺失");
            }
            DateTime? startDate = null;
            if (row.TryGetProperty("startTime", out var start) &&
                TryTimestamp(row, "startTime", out var parsedStart))
            {
                startDate = parsedStart;
            }
            terms.Add(new CalendarTerm(
                academicYear,
                semester,
                GetPlain(row, "describe"),
                startDate,
                GetOptional(row, "colorCode")));
        }
        return terms;
    }

    public async Task<CalendarData> FetchCalendarAsync(
        CalendarTerm? term,
        CancellationToken cancellationToken)
    {
        Dictionary<string, object?> param = term is null
            ? []
            : new Dictionary<string, object?>
            {
                ["xn"] = term.AcademicYear,
                ["xq"] = term.Semester,
                ["isChange"] = true,
            };
        var decoded = await PostAsync(DataUri, param, cancellationToken);
        var academicYear = GetPlain(decoded, "xn");
        var semester = GetInt(decoded, "xq");
        if (academicYear.Length == 0 || semester < 1)
        {
            throw new MobileCampusApiException("校历学年学期字段缺失");
        }
        if (!decoded.TryGetValue("schoolTimeList", out var weekRows) ||
            weekRows.ValueKind != JsonValueKind.Array)
        {
            throw new MobileCampusApiException("校历周数据格式异常");
        }
        var weeks = new List<CalendarWeek>();
        foreach (var row in weekRows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                throw new MobileCampusApiException("校历周条目格式异常");
            }
            var week = GetInt(row, "zc");
            var type = GetInt(row, "type");
            if (!TryTimestamp(row, "startTime", out var start) ||
                !TryTimestamp(row, "endTime", out var end) ||
                week < 1 || (type != 1 && type != 2) || end < start)
            {
                throw new MobileCampusApiException("校历周字段无效");
            }
            weeks.Add(new CalendarWeek(
                week,
                start,
                end,
                type == 2,
                GetPlain(row, "event"),
                GetOptional(row, "zCode")));
        }
        weeks.Sort((left, right) =>
        {
            var byStart = left.StartDate.CompareTo(right.StartDate);
            return byStart == 0 ? left.Week.CompareTo(right.Week) : byStart;
        });

        var events = new List<CalendarEvent>();
        AppendEvents(events, decoded, "schoolTimeListCommon", isCommonHoliday: true);
        AppendEvents(events, decoded, "schoolTimeListSpe", isCommonHoliday: false);
        events.Sort((left, right) => left.Date.CompareTo(right.Date));

        var startDate = weeks.Count > 0 ? weeks[0].StartDate : (DateTime?)null;
        var description = term?.Description ?? string.Empty;
        var color = term?.Color;
        return new CalendarData(
            new CalendarTerm(academicYear, semester, description, startDate, color),
            weeks,
            events);
    }

    private static void AppendEvents(
        List<CalendarEvent> events,
        Dictionary<string, JsonElement> decoded,
        string field,
        bool isCommonHoliday)
    {
        if (!decoded.TryGetValue(field, out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
        {
            return;
        }
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                throw new MobileCampusApiException("校历事件条目格式异常");
            }
            var title = GetPlain(row, "event");
            if (title.Length == 0)
            {
                title = GetPlain(row, "title");
            }
            if (title.Length == 0)
            {
                throw new MobileCampusApiException("校历事件字段缺失");
            }
            var sourceType = GetInt(row, "type");
            if (sourceType < 1)
            {
                throw new MobileCampusApiException("校历事件类型无效");
            }
            if (!TryTimestamp(row, "date", out var date))
            {
                throw new MobileCampusApiException("校历事件字段无效");
            }
            events.Add(new CalendarEvent(
                date,
                title,
                GetOptional(row, "colorCode"),
                isCommonHoliday,
                sourceType));
        }
    }

    private async Task<Dictionary<string, JsonElement>> PostAsync(
        string uri,
        Dictionary<string, object?> param,
        CancellationToken cancellationToken)
    {
        var token = await MobileCampusSessionService.GetTokenAsync(cancellationToken);
        var body = MobileCampusRequestSigner.BuildSignedBodyJson(param);
        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("token", token);
        var text = await SendAsync(request, cancellationToken);
        Dictionary<string, JsonElement>? decoded;
        try
        {
            decoded = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                text, JsonOptions);
        }
        catch (JsonException)
        {
            decoded = null;
        }
        if (decoded is null)
        {
            throw new MobileCampusApiException("移动校园校历返回了无法识别的数据");
        }
        if (decoded.TryGetValue("msgState", out var msgState) &&
            msgState.ValueKind == JsonValueKind.Number &&
            msgState.GetInt32() != 1)
        {
            var message = GetPlain(decoded, "msg");
            throw new MobileCampusApiException(
                message.Length == 0 ? "移动校园校历请求失败" : message);
        }
        return decoded;
    }

    private static async Task<string> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        request.Headers.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/139.0 Mobile Safari/537.36 lantuMobilecampus lantuMC");
        request.Headers.TryAddWithoutValidation(
            "X-Requested-With", "com.lantu.MobileCampus.chd");
        request.Headers.TryAddWithoutValidation("Origin", "file://");
        request.Headers.TryAddWithoutValidation(
            "Accept", "application/json, text/plain, */*");
        using var response = await Client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized
            or System.Net.HttpStatusCode.Forbidden ||
            ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400))
        {
            throw new MobileCampusAuthException();
        }
        if (!response.IsSuccessStatusCode)
        {
            throw new MobileCampusApiException(
                $"移动校园校历服务返回 HTTP {(int)response.StatusCode}");
        }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        var lower = text.ToLowerInvariant();
        if (lower.Contains("authserver/login") ||
            (lower.Contains("<html") && lower.Contains("登录")))
        {
            throw new MobileCampusAuthException();
        }
        return text;
    }

    private static DateTime FromTimestamp(long milliseconds)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            .ToOffset(TimeSpan.FromHours(8))
            .DateTime.Date;
    }

    private static bool TryTimestamp(
        JsonElement row,
        string field,
        out DateTime value)
    {
        value = default;
        if (row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty(field, out var raw) ||
            raw.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return false;
        }
        if (raw.ValueKind == JsonValueKind.Number)
        {
            value = FromTimestamp(raw.GetInt64());
            return true;
        }
        if (raw.ValueKind != JsonValueKind.String)
        {
            return false;
        }
        var text = raw.GetString()?.Trim() ?? string.Empty;
        if (text.Length == 0) return false;
        if (long.TryParse(text, out var milliseconds))
        {
            value = FromTimestamp(milliseconds);
            return true;
        }
        var match = System.Text.RegularExpressions.Regex.Match(
            text,
            @"^(\d{4})[-/](\d{1,2})[-/](\d{1,2})");
        if (!match.Success) return false;
        value = new DateTime(
            int.Parse(match.Groups[1].Value),
            int.Parse(match.Groups[2].Value),
            int.Parse(match.Groups[3].Value));
        return true;
    }

    private static string GetPlain(JsonElement element, string field)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(field, out var value))
        {
            return string.Empty;
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            _ => string.Empty,
        };
    }

    private static string GetPlain(Dictionary<string, JsonElement> map, string field)
    {
        return map.TryGetValue(field, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
    }

    private static int GetInt(Dictionary<string, JsonElement> map, string field)
    {
        if (!map.TryGetValue(field, out var value))
        {
            return 0;
        }
        return value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
    }

    private static string? GetOptional(JsonElement element, string field)
    {
        var text = GetPlain(element, field);
        return text.Length == 0 ? null : text;
    }

    private static int GetInt(JsonElement element, string field)
    {
        var text = GetPlain(element, field);
        return int.TryParse(text, out var value) ? value : 0;
    }
}
