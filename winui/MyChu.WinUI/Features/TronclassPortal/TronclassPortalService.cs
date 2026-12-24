using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.TronclassPortal;

public sealed record TronclassCourse(string Id, string Name, string Instructors);
public sealed record TronclassFile(string FileId, string UploadId, string ActivityId, string Name, string ActivityTitle);
public sealed record TronclassTodo(string Id, string Title, string CourseName, string? EndTime,
    string Type = "", bool IsLocked = false, int SubmitRate = 0);

/// <summary>Courseware browsing + download over the shared course-online cookie session (read-only APIs + GET download).</summary>
public sealed partial class TronclassPortalService
{
    public const string CourseBase = "https://course-online.chd.edu.cn";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<string> EnsureSessionAsync(WebView2 webView, CancellationToken token)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core, token);
        // Land on the SPA root so page-context fetch() carries browser cookies.
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            try
            {
                if (Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) &&
                    uri.Host == "course-online.chd.edu.cn" && args.IsSuccess)
                    ready.TrySetResult(true);
            }
            catch { ready.TrySetResult(false); }
        }
        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(CourseBase + "/user/index");
            try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(40), token); }
            catch (TimeoutException) { throw new InvalidOperationException("畅课页面加载超时。"); }
            await WebViewSessionStore.CaptureAsync(core, [CourseBase]);
            return WebViewSessionStore.CookieHeader(new Uri(CourseBase + "/api/my-courses")) ?? "";
        }
        finally { core.NavigationCompleted -= Completed; }
    }

    /// <summary>Runs a fetch() inside the course-online page context so cookies apply natively.</summary>
    public async Task<JsonElement> PageFetchAsync(WebView2 webView, string method, string path,
        object? body, CancellationToken token)
    {
        var bodyJson = body is null ? "null" : JsonSerializer.Serialize(body);
        var script = $$"""
(() => {
  const xhr = new XMLHttpRequest();
  xhr.open('{{method}}', '{{path}}', false);
  xhr.setRequestHeader('Accept', 'application/json, text/plain, */*');
  xhr.setRequestHeader('X-Requested-With', 'XMLHttpRequest');
  if ('{{method}}' !== 'GET') xhr.setRequestHeader('Content-Type', 'application/json');
  try { xhr.send({{bodyJson}}); } catch (error) { return JSON.stringify({ status: -1, body: String(error) }); }
  return JSON.stringify({ status: xhr.status, body: String(xhr.responseText || '').slice(0, 400000) });
})()
""";
        var raw = await webView.CoreWebView2.ExecuteScriptAsync(script);
        // ExecuteScriptAsync JSON-encodes the return value: a string result comes back double-encoded.
        var inner = raw;
        if (inner.StartsWith('"'))
        {
            inner = JsonSerializer.Deserialize<string>(inner) ?? "";
        }
        if (inner == "null" || inner.Length == 0)
            throw new HttpRequestException($"页面内脚本未返回结果（raw 长度 {raw.Length}，首字符 {(raw.Length > 0 ? raw[0] : '-')}）");
        using var wrapper = JsonDocument.Parse(inner);
        var status = wrapper.RootElement.TryGetProperty("status", out var sv) ? sv.GetInt32() : 0;
        var text = wrapper.RootElement.TryGetProperty("body", out var bv) ? bv.GetString() ?? "" : "";
        if (status == 0 && !wrapper.RootElement.ValueKind.ToString().Equals("Object"))
            throw new HttpRequestException($"页面内返回无法解析（{wrapper.RootElement.ValueKind}）：{inner[..Math.Min(120, inner.Length)]}");
        if (status == -1)
            throw new HttpRequestException($"页面内请求失败：{text}");
        if (status == 401 || status == 403)
            throw new UnauthorizedAccessException("畅课登录状态已失效，请刷新重试。");
        if (status != 200)
            throw new HttpRequestException($"请求失败（HTTP {status}）inner={inner[..Math.Min(200, inner.Length)]}");
        if (string.IsNullOrWhiteSpace(text)) return JsonDocument.Parse("{}").RootElement.Clone();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private const string MobileUserAgent =
        "Mozilla/5.0 (Linux; Android 6.0; Nexus 5 Build/MRA58N) " +
        "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 " +
        "Mobile Safari/537.36 TronClass/Common";

    private static Dictionary<string, string> Headers(string cookie)
    {
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Accept-Language"] = "zh-CN,zh;q=0.9",
            ["Cookie"] = cookie,
            ["User-Agent"] = MobileUserAgent,
            ["sec-ch-ua-platform"] = "\"Android\"",
            ["X-Requested-With"] = "XMLHttpRequest",
        };
        // TronClass also authenticates via x-session-id in addition to cookies.
        var match = Regex.Match(cookie, @"(?:^|;\s*)session_?id=([^;]+)", RegexOptions.IgnoreCase);
        if (match.Success) headers["x-session-id"] = match.Groups[1].Value.Trim();
        return headers;
    }

    public async Task<List<TronclassTodo>> FetchTodosAsync(WebView2 webView, CancellationToken token)
    {
        var body = await PageFetchAsync(webView, "GET", "/api/todos", null, token);
        JsonElement list = body;
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("todo_list", out var todos))
            list = todos;
        var result = new List<TronclassTodo>();
        if (list.ValueKind != JsonValueKind.Array) return result;
        foreach (var row in list.EnumerateArray())
        {
            var id = Text(row, "id");
            var title = Text(row, "title");
            if (title.Length == 0) continue;
            var courseName = row.TryGetProperty("course_name", out var cn) ? Text(cn, "") : "";
            string? endTime = row.TryGetProperty("end_time", out var et) && et.ValueKind == JsonValueKind.String
                ? et.GetString() : null;
            var type = row.TryGetProperty("type", out var tp)
                ? (tp.ValueKind == JsonValueKind.String ? tp.GetString() ?? "" : tp.ToString())
                : "";
            var isLocked = row.TryGetProperty("is_locked", out var lk) && lk.ValueKind == JsonValueKind.True;
            var submitRate = 0;
            if (row.TryGetProperty("submit_rate", out var sr))
            {
                if (sr.ValueKind == JsonValueKind.Number && sr.TryGetInt32(out var rate)) submitRate = rate;
                else if (sr.ValueKind == JsonValueKind.String &&
                         int.TryParse(sr.GetString(), out var rateText)) submitRate = rateText;
            }
            result.Add(new(id, title, courseName, endTime, type, isLocked, submitRate));
        }
        return result;
    }

    public async Task<List<TronclassCourse>> FetchCoursesAsync(WebView2 webView, CancellationToken token)
    {
        var payload = JsonSerializer.Serialize(new
        {
            fields = "id,name,display_name,course_code,instructors(id,name),start_date,end_date",
            page = 1,
            page_size = 50,
            conditions = new { keyword = "", classify_type = "recently_started", display_studio_list = false },
            showScorePassedStatus = false,
        });
        var body = await PageFetchAsync(webView, "POST", "/api/my-courses", new
        {
            fields = "id,name,display_name,course_code,instructors(id,name),start_date,end_date",
            page = 1,
            page_size = 50,
            conditions = new { keyword = "", classify_type = "recently_started", display_studio_list = false },
            showScorePassedStatus = false,
        }, token);
        var result = new List<TronclassCourse>();
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("courses", out var courses) &&
            courses.ValueKind == JsonValueKind.Array)
        {            foreach (var row in courses.EnumerateArray())
            {
                var id = JsonText(row, "id");
                var name = JsonText(row, "display_name");
                if (name.Length == 0) name = JsonText(row, "name");
                if (id.Length == 0 || name.Length == 0) continue;
                var instructors = "";
                if (row.TryGetProperty("instructors", out var ins) && ins.ValueKind == JsonValueKind.Array)
                {
                    var names = new List<string>();
                    foreach (var insRow in ins.EnumerateArray())
                    {
                        var n = insRow.TryGetProperty("name", out var nv) ? nv.GetString() ?? "" : "";
                        if (n.Length > 0) names.Add(n);
                    }
                    instructors = string.Join("、", names);
                }
                result.Add(new(id, name, instructors));
            }
            if (result.Count == 0)
            {
                var first = courses.ValueKind == JsonValueKind.Array && courses.GetArrayLength() > 0
                    ? courses[0].GetRawText()[..Math.Min(240, courses[0].GetRawText().Length)]
                    : "(空数组)";
                throw new HttpRequestException($"课程接口未解析出课程，首个元素：{first}");
            }
        }
        else if (body.ValueKind == JsonValueKind.Object)
        {
            var snippet = body.TryGetProperty("error", out var err) ? err.GetString() ?? "" :
                string.Concat(body.EnumerateObject().Take(4).Select(p => p.Name + " "));
            throw new HttpRequestException($"课程接口返回异常字段（{snippet.Trim()}）");
        }
        return result;
    }

    public async Task<List<TronclassFile>> FetchFilesAsync(WebView2 webView, string courseId, CancellationToken token)
    {
        var body = await PageFetchAsync(webView, "GET", $"/api/courses/{Uri.EscapeDataString(courseId)}/activities?sub_course_id=0", null, token);
        var result = new List<TronclassFile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("activities", out var activities) ||
            activities.ValueKind != JsonValueKind.Array)
        {
            var shape = body.ValueKind == JsonValueKind.Object
                ? string.Concat(body.EnumerateObject().Select(p => $"{p.Name}({p.Value.ValueKind}) "))
                : body.ValueKind.ToString();
            throw new InvalidOperationException($"课件接口返回异常结构：{shape.Trim()}");
        }
        var typeCounts = new SortedDictionary<string, int>();
        foreach (var activity in activities.EnumerateArray())
        {
            var type = JsonText(activity, "type");
            if (type.Length == 0) type = "(无类型)";
            typeCounts[type] = (typeCounts.TryGetValue(type, out var n) ? n : 0) + 1;
        }
        foreach (var activity in activities.EnumerateArray())
        {
            if (JsonText(activity, "type") != "material") continue;
            var activityId = JsonText(activity, "id");
            var activityTitle = JsonText(activity, "title");
            if (activityId.Length == 0) continue;
            if (!activity.TryGetProperty("uploads", out var uploads) ||
                uploads.ValueKind != JsonValueKind.Array) continue;
            foreach (var upload in uploads.EnumerateArray())
            {
                // Original: fileId = upload["reference_id"], uploadId = upload["id"].
                var fileId = JsonText(upload, "reference_id");
                if (fileId.Length == 0) continue;
                var uploadId = JsonText(upload, "id");
                var name = JsonText(upload, "name");
                var key = $"{activityId}:{fileId}";
                if (!seen.Add(key)) continue;
                result.Add(new(fileId, uploadId, activityId, name, activityTitle));
            }
        }
        var diagnostic = "活动类型：" + string.Join("、",
            typeCounts.Select(kvp => $"{kvp.Key}×{kvp.Value}")) + "。";
        LastDiagnostic = diagnostic;
        result.Sort((a, b) =>
        {
            var byActivity = string.CompareOrdinal(a.ActivityTitle, b.ActivityTitle);
            return byActivity != 0 ? byActivity : string.CompareOrdinal(a.Name, b.Name);
        });
        return result;
    }

    public string? LastDiagnostic { get; private set; }

    /// <summary>Streams the file to the user's Downloads folder. Single GET, no retry (download is idempotent-safe).</summary>
public async Task<string> DownloadAsync(string cookie, TronclassFile file, CancellationToken token, WebView2? webView = null)
    {
        string url;
        if (file.UploadId.Length > 0)
        {
            url = $"{CourseBase}/api/uploads/{Uri.EscapeDataString(file.UploadId)}/blob" +
                  $"?preview=true&refer_type=learning_activity&refer_id={Uri.EscapeDataString(file.ActivityId)}";
        }
        else
        {
            var reference = webView is null
                ? await GetJsonAsync(
                    $"{CourseBase}/api/uploads/reference/document/{Uri.EscapeDataString(file.FileId)}/url?preview=true",
                    cookie, token)
                : await PageFetchAsync(webView, "GET", $"/api/uploads/reference/document/{Uri.EscapeDataString(file.FileId)}/url?preview=true", null, token);
            url = reference.TryGetProperty("url", out var uv) ? uv.GetString() ?? "" : "";
            if (url.Length == 0) throw new InvalidOperationException("无法获取下载链接。");
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = CourseBase + url;
        }
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        Directory.CreateDirectory(downloads);
        var fileName = file.Name.Length > 0 ? file.Name : "courseware";
        var target = Path.Combine(downloads, MakeSafeFileName(fileName));
        var counter = 1;
        while (File.Exists(target))
        {
            var withoutExtension = Path.GetFileNameWithoutExtension(fileName);
            var extension = Path.GetExtension(fileName);
            target = Path.Combine(downloads, $"{withoutExtension} ({counter++}){extension}");
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (key, value) in Headers(cookie)) request.Headers.TryAddWithoutValidation(key, value);
        using var response = await Client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        await using var output = File.Create(target);
        await stream.CopyToAsync(output, token);
        return target;
    }

    internal static string MakeSafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        var result = sb.ToString().Trim();
        return result.Length == 0 ? "courseware" : result;
    }

    private static async Task<JsonElement> GetJsonAsync(string url, string cookie, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (key, value) in Headers(cookie)) request.Headers.TryAddWithoutValidation(key, value);
        using var response = await Client.SendAsync(request, token);
        if ((int)response.StatusCode == 401 || (int)response.StatusCode == 403)
            throw new UnauthorizedAccessException("畅课登录状态已失效，请刷新重试。");
        if ((int)response.StatusCode != 200)
            throw new HttpRequestException($"请求失败（HTTP {(int)response.StatusCode}）");
        var text = await response.Content.ReadAsStringAsync(token);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string JsonText(JsonElement element, string field = "")
    {
        JsonElement value = element;
        if (field.Length > 0)
        {
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(field, out value)) return "";
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            _ => "",
        };
    }

    private static string Text(JsonElement element, string field)
    {
        if (field.Length == 0) return element.ValueKind == JsonValueKind.String ? element.GetString() ?? "" : "";
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(field, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";
    }
}
