using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.Chaoxing;

/// <summary>
/// 自学通网页/接口解析，严格区分空列表与登录/验证/改版错误。
/// 逐条对照 Flutter <c>chaoxing_parser.dart</c>。
/// </summary>
public static class ChaoxingParser
{
    public static ChaoxingException Invalid => new(ChaoxingFailure.InvalidResponse);

    public static void CheckResponse(int statusCode, string body, string? location = null)
    {
        var lower = (body ?? string.Empty).ToLowerInvariant();
        var redirect = (location ?? string.Empty).ToLowerInvariant();
        if (statusCode == 202 || redirect.Contains("antispider") || lower.Contains("antispider") ||
            lower.Contains("访问验证") || lower.Contains("安全验证"))
        {
            throw new ChaoxingException(ChaoxingFailure.Verification);
        }
        if (statusCode == 401 || statusCode == 403 || redirect.Contains("passport2") ||
            lower.Contains("passport2.chaoxing.com/login") || lower.Contains("id=\"loginform\"") ||
            (lower.Contains("id=\"phone\"") && lower.Contains("id=\"pwd\"")))
        {
            throw new ChaoxingException(ChaoxingFailure.Authentication);
        }
        if (statusCode != 200) throw new ChaoxingException(ChaoxingFailure.Unavailable);
    }

    private static JsonDocument ParseJsonObject(string body)
    {
        CheckResponse(200, body);
        try
        {
            var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                throw Invalid;
            }
            return document;
        }
        catch (JsonException)
        {
            throw Invalid;
        }
    }

    private static string JsonText(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value))
            {
                return value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString() ?? string.Empty,
                    JsonValueKind.Number => value.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => string.Empty,
                };
            }
        }
        return string.Empty;
    }

    /// <summary>value?.toString()：数字与布尔按字面量转字符串。</summary>
    private static string ScalarString(JsonElement parent, params string[] names)
    {
        foreach (var name in names)
        {
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value))
                continue;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? string.Empty,
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "True",
                JsonValueKind.False => "False",
                JsonValueKind.Null => string.Empty,
                _ => string.Empty,
            };
        }
        return string.Empty;
    }

    private static string Id(JsonElement parent, params string[] names)
    {
        var text = ScalarString(parent, names);
        return Regex.IsMatch(text, "^\\d+$") ? text : string.Empty;
    }

    private static bool Has(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out _);

    private static string TextOf(string? value) =>
        WebUtility.HtmlDecode(StripTags(value ?? string.Empty)).Trim();

    public static List<ChaoxingItem> ParseCourses(string body)
    {
        using var document = ParseJsonObject(body);
        var data = document.RootElement;
        var resultOk = data.TryGetProperty("result", out var result) &&
            ((result.ValueKind == JsonValueKind.Number && result.GetRawText() == "1") ||
             result.ValueKind == JsonValueKind.True);
        if (!resultOk) throw new ChaoxingException(ChaoxingFailure.Authentication);
        if (!data.TryGetProperty("channelList", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw Invalid;
        var map = new List<ChaoxingItem>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) throw Invalid;
            if (!row.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
                throw Invalid;
            if (!content.TryGetProperty("course", out var container) ||
                container.ValueKind == JsonValueKind.Null)
                continue;
            JsonElement raw;
            if (container.ValueKind == JsonValueKind.Object)
            {
                raw = container.TryGetProperty("data", out var inner) ? inner : default;
            }
            else
            {
                raw = container;
            }
            if (raw.ValueKind == JsonValueKind.Array)
            {
                if (raw.GetArrayLength() == 0) continue;
                raw = raw[0];
            }
            if (raw.ValueKind != JsonValueKind.Object) throw Invalid;
            var course = raw;
            if (course.ValueKind != JsonValueKind.Object) throw Invalid;
            var courseId = Id(course, "id");
            var classId = Id(content, "id");
            if (classId.Length == 0) classId = Id(content, "clazzId");
            if (classId.Length == 0) classId = Id(row, "key");
            var title = TextOf(JsonText(course, "name"));
            if (courseId.Length == 0 || classId.Length == 0 || title.Length == 0) throw Invalid;
            var cpi = Id(content, "cpi");
            var query = ChaoxingEndpoints.BuildQuery(
            [
                ("courseId", courseId),
                ("clazzid", classId),
                ("cpi", cpi.Length > 0 ? cpi : null),
            ]);
            var uri = new Uri("https://mooc1.chaoxing.com/mycourse/studentcourse?" + query);
            var key = $"{courseId}:{classId}";
            var item = new ChaoxingItem(key, title, TextOf(JsonText(course, "teacherfactor")),
                ChaoxingTaskStatus.Unknown, string.Empty, null, ChaoxingTimeQuality.Unknown, uri, uri, false);
            if (seen.ContainsKey(key)) map[seen[key]] = item;
            else { seen[key] = map.Count; map.Add(item); }
        }
        return map;
    }

    public static List<ChaoxingItem> ParseTasks(string body, bool exams, DateTimeOffset now)
    {
        CheckResponse(200, body);
        var rows = exams ? SelectExamRows(body) : SelectAssignmentRows(body);
        if (rows.Count == 0)
        {
            if (ConfirmedEmpty(body, exams)) return [];
            throw Invalid;
        }
        var map = new List<ChaoxingItem>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var title = exams
                ? TextOf(row.Attributes.GetValueOrDefault("title") ?? TagText(row.Html, "dt"))
                : TextOf(FirstParagraphTitle(row.Html));
            row.Attributes.TryGetValue("data", out var rawUri);
            if (title.Length == 0 || string.IsNullOrEmpty(rawUri)) throw Invalid;
            var baseUri = exams ? ChaoxingEndpoints.Exams : ChaoxingEndpoints.Assignments;
            Uri resolved;
            try { resolved = new Uri(baseUri, rawUri); }
            catch (UriFormatException) { throw Invalid; }
            if (!ChaoxingEndpoints.AllowsDetailUri(resolved)) throw Invalid;
            var parameters = ParseQuery(resolved.Query);
            var taskId = FirstId(parameters, "taskrefId", "examId", "workId");
            var courseId = FirstId(parameters, "courseId", "courseid");
            var classId = FirstId(parameters, "clazzId", "classId", "clazzid");
            if (taskId.Length == 0)
            {
                // 新版作业列表会在最前面放一条“已互评”入口（eval-list，
                // 只带 workRelationId），它与正式作业条目重复且无法打开详情。
                if (!exams && rawUri.Contains("eval-list", StringComparison.Ordinal) &&
                    parameters.ContainsKey("workRelationId"))
                    continue;
                throw Invalid;
            }
            var rowText = StripTags(row.Html);
            var courseMatch = Regex.Match(rowText, "《([^》]+)》");
            var courseName = courseMatch.Success ? courseMatch.Groups[1].Value.Trim() : string.Empty;
            var state = exams ? ClassElementText(row.Html, "ks_state") : ClassElementText(row.Html, "status");
            if (state.Length == 0 && !exams)
            {
                // 2026 改版后的作业列表状态 span 不再带 class。
                var option = Regex.Match(row.Html,
                    "(?is)<div\\b[^>]*role\\s*=\\s*[\"']option[\"'][^>]*>(.*?)</div>");
                if (option.Success)
                {
                    var afterTitle = Regex.Match(option.Groups[1].Value,
                        "(?is)</p>\\s*<span\\b[^>]*>(.*?)</span>");
                    if (afterTitle.Success)
                    {
                        var candidate = TextOf(afterTitle.Groups[1].Value);
                        if (candidate.Length > 0 && !candidate.StartsWith('《'))
                            state = candidate;
                    }
                }
            }
            var status = TaskStatus(state, row.Attributes.GetValueOrDefault("data-stopexam") == "1");
            var explicitTime = row.Attributes.GetValueOrDefault(exams ? "data-starttime" : "data-endtime");
            var labelPattern = exams
                ? "(?:考试时间|开始时间|领取时间)[：:]?\\s*"
                : "(?:截止时间|结束时间)[：:]?\\s*";
            var labelMatch = Regex.Match(rowText, labelPattern + "(" + DatePattern + ")");
            var exact = ParseTimestamp(explicitTime) ??
                        ParseTimestamp(labelMatch.Success ? labelMatch.Groups[1].Value : null);
            var estimated = exams ? null : Remaining(rowText, now);
            var canonicalQuery = ChaoxingEndpoints.BuildQuery(
            [
                ("taskrefId", taskId),
                ("courseId", courseId.Length > 0 ? courseId : null),
                ("classId", classId.Length > 0 ? classId : null),
                ("ut", "s"),
            ]);
            var canonical = new Uri(
                "https://mooc1-api.chaoxing.com" +
                (exams ? "/exam-ans/exam/phone/task-exam" : "/mooc-ans/work/phone/task-work") +
                "?" + canonicalQuery);
            var key = $"{courseId}:{classId}:{taskId}";
            var quality = exact is not null ? ChaoxingTimeQuality.Exact
                : estimated is not null ? ChaoxingTimeQuality.Estimated
                : ChaoxingTimeQuality.Unknown;
            var item = new ChaoxingItem(key, title, courseName, status, state, exact ?? estimated,
                quality, canonical, resolved, false);
            if (index.ContainsKey(key)) map[index[key]] = item;
            else { index[key] = map.Count; map.Add(item); }
        }
        return map;
    }

    public static ChaoxingTaskStatus TaskStatus(string text, bool notOpen = false)
    {
        if (notOpen || text.Contains("未开始") || text.Contains("未开放")) return ChaoxingTaskStatus.NotOpen;
        if (text.Contains("退回") || text.Contains("打回")) return ChaoxingTaskStatus.Returned;
        if (text.Contains("未提交") || text.Contains("未交") || text.Contains("进行中")) return ChaoxingTaskStatus.Pending;
        if (text.Contains("已批阅") || text.Contains("已完成")) return ChaoxingTaskStatus.Graded;
        if (text.Contains("已提交") || text.Contains("待批阅")) return ChaoxingTaskStatus.Submitted;
        if (text.Contains("已截止") || text.Contains("已结束")) return ChaoxingTaskStatus.Closed;
        return ChaoxingTaskStatus.Unknown;
    }

    public const string DatePattern =
        "20\\d{2}[-/]\\d{1,2}[-/]\\d{1,2}[ T]\\d{1,2}:\\d{2}(?::\\d{2})?(?:Z|[+-]\\d{2}:\\d{2})?";

    public static DateTimeOffset? ParseTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var raw = value.Trim();
        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch) &&
            epoch > 1000000000)
        {
            var milliseconds = epoch < 100000000000 ? epoch * 1000 : epoch;
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToUniversalTime();
        }
        var match = Regex.Match(raw, DatePattern);
        if (!match.Success) return null;
        var normalized = match.Value.Replace('/', '-');
        var parts = Regex.Match(normalized, "^(\\d+)-(\\d+)-(\\d+)[ T](\\d+):(\\d+)(?::(\\d+))?");
        if (!parts.Success) return null;
        var numbers = new int[6];
        for (var i = 1; i <= 6; i++)
        {
            numbers[i - 1] = int.TryParse(parts.Groups[i].Success ? parts.Groups[i].Value : "0",
                NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        }
        try
        {
            var day = new DateTime(numbers[0], numbers[1], numbers[2]);
            if (day.Year != numbers[0] || day.Month != numbers[1] || day.Day != numbers[2] ||
                numbers[3] > 23 || numbers[4] > 59 || numbers[5] > 59)
                return null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        if (Regex.IsMatch(normalized, "(Z|[+-]\\d{2}:\\d{2})$"))
        {
            return DateTimeOffset.TryParse(normalized, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var offset) ? offset.ToUniversalTime() : null;
        }
        var text = normalized.Replace(' ', 'T') + "+08:00";
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var local) ? local.ToUniversalTime() : null;
    }

    private static DateTimeOffset? Remaining(string text, DateTimeOffset now)
    {
        var match = Regex.Match(text, "剩余\\s*((?:\\d+\\s*(?:天|小时|分钟)\\s*)+)");
        if (!match.Success) return null;
        var remaining = match.Groups[1].Value;
        int Count(string unit)
        {
            var unitMatch = Regex.Match(remaining, "(\\d+)\\s*" + unit);
            return unitMatch.Success && int.TryParse(unitMatch.Groups[1].Value, out var count) ? count : 0;
        }
        return now.ToUniversalTime()
            .AddDays(Count("天"))
            .AddHours(Count("小时"))
            .AddMinutes(Count("分钟"));
    }

    public static ChaoxingPageData ParseNotices(string body, DateTimeOffset now, string? previousCursor = null)
    {
        using var document = ParseJsonObject(body);
        var data = document.RootElement;
        if (!data.TryGetProperty("notices", out var notices) || notices.ValueKind != JsonValueKind.Object ||
            !notices.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
            throw Invalid;
        var map = new List<ChaoxingItem>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in list.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) throw Invalid;
            var id = ScalarString(row, "uuid", "id");
            if (!Regex.IsMatch(id, "^[A-Za-z0-9_$-]+$")) throw Invalid;
            var title = NoticeTitle(row);
            if (title.Length == 0) throw Invalid;
            var noticeUri = new Uri("https://notice.chaoxing.com/pc/notice/myNotice");
            var unreadRaw = ScalarString(row, "isread", "isRead");
            var unread = unreadRaw is "0" or "false";
            var item = new ChaoxingItem(id, title,
                TextOf(ScalarString(row, "createrName", "sendPersonName", "senderName")),
                ChaoxingTaskStatus.Unknown, string.Empty,
                ParseTimestamp(FirstNotEmpty(ScalarString(row, "sendTime"), ScalarString(row, "insertTime"))),
                ChaoxingTimeQuality.Exact, noticeUri, noticeUri, unread);
            if (index.ContainsKey(id)) map[index[id]] = item;
            else { index[id] = map.Count; map.Add(item); }
        }
        var cursor = ScalarString(notices, "lastGetId");
        var resultCursor = map.Count == 0 || cursor.Length == 0 || cursor == previousCursor ? null : cursor;
        return new ChaoxingPageData(map, now.ToUniversalTime(), resultCursor);
    }

    private static string NoticeTitle(JsonElement row)
    {
        var title = TextOf(ScalarString(row, "title"));
        if (title.Length > 0) return title;
        try
        {
            JsonElement attachment = row.TryGetProperty("attachment", out var raw) ? raw.Clone() : default;
            if (attachment.ValueKind == JsonValueKind.String)
            {
                var text = attachment.GetString() ?? string.Empty;
                if (string.IsNullOrEmpty(text)) return FallbackTitle(row);
                using var parsed = JsonDocument.Parse(text);
                title = FindAttachmentTitle(parsed.RootElement);
            }
            else if (attachment.ValueKind == JsonValueKind.Array)
            {
                title = FindAttachmentTitle(attachment);
            }
            else
            {
                title = string.Empty;
            }
            if (title.Length > 0) return title;
        }
        catch (JsonException)
        {
            // fall through to content summary
        }
        return FallbackTitle(row);
    }

    private static string FallbackTitle(JsonElement row)
    {
        var content = TextOf(ScalarString(row, "content")).Split('\r', '\n')[0];
        if (content.Length == 0) return "无标题通知";
        return content.Length > 100 ? content[..100] : content;
    }

    private static string FindAttachmentTitle(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) return string.Empty;
        foreach (var entry in value.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            foreach (var property in entry.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Object) continue;
                var inner = TextOf(ScalarString(property.Value, "title"));
                if (inner.Length > 0) return inner;
            }
        }
        return string.Empty;
    }

    public static ChaoxingNoticeDetail ParseNoticeDetail(string body)
    {
        using var document = ParseJsonObject(body);
        var data = document.RootElement;
        if (!data.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.True ||
            !data.TryGetProperty("msg", out var message) || message.ValueKind != JsonValueKind.Object)
            throw Invalid;
        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
            throw Invalid;
        var html = content.GetString() ?? string.Empty;
        var text = HtmlToPlainText(html);
        var attachments = ParseAttachments(
            message.TryGetProperty("attachment", out var rawAttachment) ? rawAttachment.Clone() : default);
        return new ChaoxingNoticeDetail(text, attachments);
    }

    private static string HtmlToPlainText(string html)
    {
        var value = Regex.Replace(html, "(?is)<(script|style)\\b[^>]*>.*?</\\1>", string.Empty);
        value = Regex.Replace(value, "(?is)<br\\b[^>]*>", "\n");
        value = Regex.Replace(value, "(?is)</(p|div|li)\\s*>", "\n");
        return TextOf(value);
    }

    private static List<ChaoxingNoticeAttachment> ParseAttachments(JsonElement raw)
    {
        var result = new List<ChaoxingNoticeAttachment>();
        if (raw.ValueKind == JsonValueKind.Undefined || raw.ValueKind == JsonValueKind.Null) return result;
        JsonElement decoded = raw;
        if (raw.ValueKind == JsonValueKind.String)
        {
            var text = raw.GetString() ?? string.Empty;
            if (text.Trim().Length == 0) return result;
            try
            {
                using var document = JsonDocument.Parse(text);
                decoded = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                return result;
            }
        }
        if (decoded.ValueKind != JsonValueKind.Array) return result;
        foreach (var entry in decoded.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            var candidate = ExtractAttachment(entry);
            if (candidate is not null) { result.Add(candidate); continue; }
            foreach (var property in entry.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Object) continue;
                var nested = ExtractAttachment(property.Value);
                if (nested is not null) result.Add(nested);
            }
        }
        return result;
    }

    private static ChaoxingNoticeAttachment? ExtractAttachment(JsonElement map)
    {
        var urlText = ScalarString(map, "url", "downloadUrl", "attUrl").Trim();
        if (urlText.Length == 0) return null;
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var uri)) return null;
        if (!ChaoxingEndpoints.AllowsDetailUri(uri)) return null;
        var name = TextOf(ScalarString(map, "name", "title", "fileName"));
        return new ChaoxingNoticeAttachment(name.Length > 0 ? name : "附件", uri);
    }

    /// <summary>从 i.chaoxing.com/base 页面尽力提取显示名称。</summary>
    public static string? ProfileName(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        var selectors = new[]
        {
            "(?is)<p\\b[^>]*class\\s*=\\s*\"[^\"]*\\buserName\\b[^\"]*\"[^>]*>(.*?)</p>",
            "(?is)<[a-zA-Z0-9]+\\b[^>]*class\\s*=\\s*\"[^\"]*\\buser_name\\b[^\"]*\"[^>]*>(.*?)</[a-zA-Z0-9]+>",
            "(?is)<[a-zA-Z0-9]+\\b[^>]*id\\s*=\\s*\"userName\"[^>]*>(.*?)</[a-zA-Z0-9]+>",
            "(?is)<[a-zA-Z0-9]+\\b[^>]*class\\s*=\\s*\"[^\"]*\\bpersonalName\\b[^\"]*\"[^>]*>(.*?)</[a-zA-Z0-9]+>",
        };
        foreach (var selector in selectors)
        {
            var match = Regex.Match(body, selector);
            if (!match.Success) continue;
            var text = TextOf(match.Groups[1].Value);
            if (text.Length > 0) return text;
        }
        var dataName = Regex.Match(body, "(?is)<[a-zA-Z0-9]+\\b[^>]*\\bdata-name\\s*=\\s*\"([^\"]*)\"[^>]*>");
        if (dataName.Success)
        {
            var name = WebUtility.HtmlDecode(dataName.Groups[1].Value).Trim();
            if (name.Length > 0) return name;
        }
        return null;
    }

    // ---------- HTML helpers (lightweight, regex-based) ----------

    private sealed record Row(string AttributesText, Dictionary<string, string> Attributes, string Html);

    private static string StripTags(string html) => Regex.Replace(html, "(?is)<[^>]+>", string.Empty);

    private static string TagText(string html, string tag)
    {
        var match = Regex.Match(html, $"(?is)<{tag}\\b[^>]*>(.*?)</{tag}>");
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    private static string FirstParagraphTitle(string html)
    {
        var option = Regex.Match(html,
            "(?is)<div\\b[^>]*role\\s*=\\s*[\"']option[\"'][^>]*>.*?<p\\b[^>]*>(.*?)</p>");
        if (option.Success) return option.Groups[1].Value;
        var paragraph = Regex.Match(html, "(?is)<p\\b[^>]*>(.*?)</p>");
        return paragraph.Success ? paragraph.Groups[1].Value : string.Empty;
    }

    private static string ClassElementText(string html, string className)
    {
        var match = Regex.Match(html,
            $"(?is)<([a-zA-Z0-9]+)\\b[^>]*class\\s*=\\s*[\"'][^\"']*\\b{className}\\b[^\"']*[\"'][^>]*>(.*?)</\\1>");
        return match.Success ? TextOf(match.Groups[2].Value) : string.Empty;
    }

    private static Dictionary<string, string> ParseAttributes(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(text,
                     "(?is)([A-Za-z_:][-A-Za-z0-9_:.]*)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)')"))
        {
            var value = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
            result[match.Groups[1].Value] = WebUtility.HtmlDecode(value);
        }
        return result;
    }

    private static List<Row> ExtractListItems(string html, Func<Row, bool> filter)
    {
        var rows = new List<Row>();
        foreach (Match match in Regex.Matches(html, "(?is)<li\\b([^>]*)>(.*?)</li>"))
        {
            var attrs = ParseAttributes(match.Groups[1].Value);
            var row = new Row(match.Groups[1].Value, attrs, match.Groups[2].Value);
            if (filter(row)) rows.Add(row);
        }
        return rows;
    }

    private static List<Row> SelectAssignmentRows(string body) =>
        ExtractListItems(body, row =>
            row.Attributes.TryGetValue("onclick", out var onclick) &&
            onclick.TrimStart().StartsWith("goTask", StringComparison.OrdinalIgnoreCase));

    private static List<Row> SelectExamRows(string body)
    {
        var rows = new List<Row>();
        var seenData = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match list in Regex.Matches(body,
                     "(?is)<(ul|div|section)\\b[^>]*class\\s*=\\s*[\"'][^\"']*\\bks_list\\b[^\"']*[\"'][^>]*>(.*?)</\\1>"))
        {
            foreach (var row in ExtractListItems(list.Groups[2].Value, _ => true))
            {
                if (row.Attributes.TryGetValue("data", out var data) && seenData.Add(data)) rows.Add(row);
                else rows.Add(row);
            }
        }
        foreach (Match match in Regex.Matches(body, "(?is)<li\\b([^>]*)>(.*?)</li>"))
        {
            var attrs = ParseAttributes(match.Groups[1].Value);
            if (!attrs.TryGetValue("data", out var data) || !data.Contains("task-exam", StringComparison.Ordinal)) continue;
            if (seenData.Add(data)) rows.Add(new Row(match.Groups[1].Value, attrs, match.Groups[2].Value));
        }
        return rows;
    }

    private static bool ConfirmedEmpty(string body, bool exams)
    {
        var text = Regex.Replace(TextOf(body), "\\s+", string.Empty);
        return exams
            ? text.Contains("暂无考试") || text.Contains("没有考试") || text.Contains("无考试")
            : text.Contains("暂无作业") || text.Contains("没有作业") || text.Contains("无作业");
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query)) return result;
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=');
            var key = index >= 0 ? pair[..index] : pair;
            var value = index >= 0 ? pair[(index + 1)..] : string.Empty;
            result[Uri.UnescapeDataString(key.Replace('+', ' '))] = Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        return result;
    }

    private static string FirstId(Dictionary<string, string> parameters, params string[] names)
    {
        foreach (var name in names)
        {
            if (parameters.TryGetValue(name, out var value) && Regex.IsMatch(value, "^\\d+$")) return value;
        }
        return string.Empty;
    }

    private static string FirstNotEmpty(params string[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? string.Empty;
}
