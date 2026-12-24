using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.SyllabusQuery;

/// <summary>
/// Port of the Flutter undergraduate syllabus query (stdSyllabus.action →
/// dataQuery.action calendar → stdSyllabus!search.action) over the shared
/// EAMS WebView session. Page-context synchronous XHR is used because the
/// Tronclass/eams session is cookie-only on this origin.
/// </summary>
public sealed class EamsSyllabusFetcher
{
    private const string Origin = "http://bkjw.chd.edu.cn";
    private const string OverviewUrl = Origin + "/eams/stdSyllabus.action";
    private const string DataQueryUrl = Origin + "/eams/dataQuery.action";
    private const string SearchUrl = Origin + "/eams/stdSyllabus!search.action";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);

    public async Task<(List<SyllabusSemesterOption> Semesters, string DefaultId)> FetchSemestersAsync(
        WebView2 webView, CancellationToken token)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        if (!await NavigateAndWaitAsync(core, OverviewUrl, token))
            throw new SyllabusQueryException("排课查询页加载超时，请确认统一身份会话仍然有效。");
        await Task.Delay(700, token);

        var html = DecodeString(await core.ExecuteScriptAsync("document.documentElement.outerHTML")) ?? "";
        var tagId = SyllabusParser.SyllabusSemesterTagId(html)
                    ?? throw new SyllabusQueryException("未找到教务学期参数");
        var defaultId = SyllabusParser.SyllabusDefaultSemester(html);

        var form = FormEncode(new Dictionary<string, string>
        {
            ["tagId"] = tagId,
            ["dataType"] = "semesterCalendar",
            ["value"] = defaultId,
            ["empty"] = "false",
        });
        var calendar = await PostFormAsync(core, DataQueryUrl, form);
        if (calendar.Status != 200 && calendar.Text.Length == 0)
            throw new SyllabusQueryException($"学期数据读取失败（HTTP {calendar.Status}）");
        var options = SyllabusParser.ParseSemesterCalendar(calendar.Text, defaultId);
        if (options.Count == 0)
        {
            if (calendar.Text.Contains("authserver", StringComparison.OrdinalIgnoreCase) ||
                calendar.Text.Contains("统一身份认证", StringComparison.Ordinal))
                throw new SyllabusAuthException();
            throw new SyllabusQueryException("未找到教务学期数据");
        }
        return (SyllabusParser.SortNewestFirst(options), defaultId);
    }

    public async Task<SyllabusPageData> SearchAsync(
        WebView2 webView,
        string semesterId,
        SyllabusSearchFilters filters,
        int pageNo,
        CancellationToken token)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        var form = FormEncode(new Dictionary<string, string>
        {
            ["lesson.no"] = filters.LessonNo,
            ["lesson.course.code"] = filters.CourseCode,
            ["lesson.course.name"] = filters.CourseName,
            ["lesson.courseType.name"] = filters.CourseTypeName,
            ["lesson.teachClass.name"] = filters.TeachClassName,
            ["teacher.name"] = filters.TeacherName,
            ["lesson.teachClass.stdCount"] = "",
            ["lesson.teachClass.limitCount"] = "",
            ["lesson.course.credits"] = "",
            ["lesson.coursePeriod"] = "",
            ["lesson.project.id"] = "1",
            ["lesson.semester.id"] = semesterId,
            ["_"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
            ["pageNo"] = pageNo.ToString(),
        });
        var result = await PostFormAsync(core, SearchUrl, form);
        if (result.Text.Contains("authserver", StringComparison.OrdinalIgnoreCase) &&
            !result.Text.Contains("课程序号", StringComparison.Ordinal))
        {
            throw new SyllabusAuthException();
        }
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var tables = JsonSerializer.Deserialize<List<SyllabusRawTable>>(result.TablesJson, options) ?? [];
        return SyllabusParser.ParseSearchPage(result.Text, tables);
    }

    private sealed record PostResult(int Status, string Text, string TablesJson);

    private async Task<PostResult> PostFormAsync(CoreWebView2 core, string url, string body)
    {
        var script = $$"""
(() => {
  var xhr = new XMLHttpRequest();
  try {
    xhr.open('POST', {{JsonSerializer.Serialize(url)}}, false);
    xhr.setRequestHeader('Content-Type', 'application/x-www-form-urlencoded; charset=UTF-8');
    xhr.setRequestHeader('Accept', 'text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8');
    xhr.send({{JsonSerializer.Serialize(body)}});
  } catch (error) {
    return JSON.stringify({ status: -1, text: String(error), tables: '[]' });
  }
  var html = xhr.responseText || '';
  var doc = new DOMParser().parseFromString(html, 'text/html');
  var tables = [];
  var rawTables = doc.querySelectorAll('table');
  for (var i = 0; i < rawTables.length; i++) {
    var rows = [];
    var trs = rawTables[i].querySelectorAll('tr');
    for (var j = 0; j < trs.length; j++) {
      var cells = [];
      var children = trs[j].children;
      for (var k = 0; k < children.length; k++) {
        var tag = (children[k].tagName || '').toLowerCase();
        if (tag === 'td' || tag === 'th') {
          cells.push(String(children[k].innerText || children[k].textContent || '').replace(/\s+/g, ' ').trim());
        }
      }
      if (cells.length === 0) continue;
      var checkbox = trs[j].querySelector('input[name="lesson.id"]');
      rows.push({ cells: cells, lessonId: checkbox ? String(checkbox.value || '') : '' });
    }
    tables.push({ rows: rows });
  }
  return JSON.stringify({ status: xhr.status, text: html, tables: JSON.stringify(tables) });
})()
""";
        var raw = await core.ExecuteScriptAsync(script);
        var json = DecodeString(raw);
        if (string.IsNullOrWhiteSpace(json))
            throw new SyllabusQueryException("排课查询脚本没有返回结果。");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var status = root.TryGetProperty("status", out var s) ? s.GetInt32() : -1;
        var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
        var tables = root.TryGetProperty("tables", out var tb) ? tb.GetString() ?? "[]" : "[]";
        if (status == -1) throw new SyllabusQueryException("排课请求失败：" + text);
        if (status == 401 || status == 403) throw new SyllabusAuthException();
        return new PostResult(status, text, tables);
    }

    private static async Task<bool> NavigateAndWaitAsync(
        CoreWebView2 core, string url, CancellationToken token)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args) =>
            completion.TrySetResult(args.IsSuccess);

        core.NavigationCompleted += OnNavigationCompleted;
        try
        {
            core.Navigate(url);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(Timeout);
            try
            {
                return await completion.Task.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                return false;
            }
        }
        finally
        {
            core.NavigationCompleted -= OnNavigationCompleted;
        }
    }

    private static string FormEncode(Dictionary<string, string> pairs) =>
        string.Join("&", pairs.Select(pair =>
            Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));

    private static string? DecodeString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "null") return null;
        try
        {
            using var document = JsonDocument.Parse(raw);
            return document.RootElement.ValueKind == JsonValueKind.String
                ? document.RootElement.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }
}
