using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Features.SyllabusQuery;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.AcademicExams;

public sealed class ExamFetchException : Exception
{
    public ExamFetchException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Headless EAMS exam reader. The overview page is inspected first, then the
/// explicit all-batch detail endpoint is used when needed, mirroring the
/// Flutter service's overview → detail fallback.
/// </summary>
public sealed class EamsExamFetcher
{
    private const string OverviewUrl =
        "http://bkjw.chd.edu.cn/eams/stdExamTable.action";
    private const string DetailUrl =
        "http://bkjw.chd.edu.cn/eams/stdExamTable!examTable.action";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);

    private const string ReadTablesScript = """
(function () {
  function cellText(cell) {
    return String((cell && (cell.innerText || cell.textContent)) || '')
      .replace(/\s+/g, ' ').trim();
  }
  var tables = [];
  var rawTables = document.querySelectorAll('table');
  for (var i = 0; i < rawTables.length; i++) {
    var rows = [];
    var trs = rawTables[i].querySelectorAll('tr');
    for (var j = 0; j < trs.length; j++) {
      var cells = [];
      var children = trs[j].children;
      for (var k = 0; k < children.length; k++) {
        var tag = (children[k].tagName || '').toLowerCase();
        if (tag === 'td' || tag === 'th') {
          cells.push(cellText(children[k]));
        }
      }
      if (cells.length > 0) rows.push(cells);
    }
    if (rows.length > 0) tables.push(rows);
  }
  return JSON.stringify(tables);
})();
""";

    private const string ReadOptionsScript = """
(function () {
  function options(name) {
    var select = document.querySelector('select[name="' + name + '"]');
    if (!select) return [];
    var result = [];
    for (var i = 0; i < select.options.length; i++) {
      var option = select.options[i];
      var id = String(option.value || '').trim();
      if (!id) continue;
      result.push({
        id: id,
        label: String(option.textContent || '').trim(),
        selected: !!option.selected
      });
    }
    return result;
  }
  var semesters = options('semester.id');
  if (semesters.length === 0) {
    var targetNode = document.querySelector('#semesterCalendar_target');
    var target = targetNode
      ? String(targetNode.value || targetNode.getAttribute('value') || '').trim()
      : '';
    var yearNode = document.querySelector('#semesterCalendar_year');
    var year = yearNode
      ? String(yearNode.value || yearNode.getAttribute('value') || '').trim()
      : '';
    var cells = document.querySelectorAll('#semesterCalendar_termTb td');
    for (var i = 0; i < cells.length; i++) {
      var value = cells[i].getAttribute('val');
      if (!value) continue;
      var label = String(cells[i].textContent || '').replace(/\s+/g, ' ').trim();
      if (year && label.indexOf(year) < 0) label = year + ' ' + label;
      semesters.push({
        id: String(value).trim(),
        label: label,
        selected: String(value).trim() === target
      });
    }
    if (semesters.length === 0 && target) {
      var fallbackLabel = target;
      var inputs = document.querySelectorAll('input');
      for (var j = 0; j < inputs.length; j++) {
        var inputValue = String(inputs[j].value || '').trim();
        if (inputValue.indexOf('学年') >= 0 && inputValue.indexOf('学期') >= 0) {
          fallbackLabel = inputValue;
          break;
        }
      }
      semesters.push({ id: target, label: fallbackLabel, selected: true });
    }
  }
  var batches = options('examBatch.id');
  var hidden = document.querySelector('input[name="semester.id"]');
  var hiddenValue = hidden && hidden.value ? String(hidden.value).trim() : '';
  var selected = '';
  for (var i = 0; i < semesters.length; i++) {
    if (semesters[i].selected) selected = semesters[i].id;
  }
  if (!selected && hiddenValue) selected = hiddenValue;
  return JSON.stringify({
    semesters: semesters,
    batches: batches,
    defaultSemesterId: selected
  });
})();
""";

    public async Task<ExamFetchResult> FetchAsync(
        WebView2 webView,
        string? semesterId,
        string? batchId,
        bool loadOptions,
        CancellationToken cancellationToken)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        var semesters = new List<ExamSemesterOption>();
        var batches = new List<ExamBatchOption>();
        string? defaultSemesterId = null;

        if (loadOptions)
        {
            if (!await NavigateAndWaitAsync(core, OverviewUrl, cancellationToken))
            {
                throw new ExamFetchException("考试页加载超时，请确认统一身份会话仍然有效。");
            }

            await Task.Delay(800, cancellationToken);
            var options = await ReadOptionsAsync(core);
            semesters = options.Semesters;
            batches = options.Batches;
            defaultSemesterId = options.DefaultSemesterId;

            // 考试总览页的学期控件只展示当前学年或旧学年的少量选项，
            // 不能代表完整学期列表。每次都复用排课查询页的 semesterCalendar
            // 目录，显示全部学期；默认选中当前学年学期，避免初始读到旧学期。
            try
            {
                var syllabus = await new EamsSyllabusFetcher().FetchSemestersAsync(webView, cancellationToken);
                if (syllabus.Semesters.Count > 0)
                {
                    var catalog = syllabus.Semesters
                        .Select(option => new ExamSemesterOption(option.Id, option.Label, option.Selected))
                        .ToList();
                    defaultSemesterId =
                        MatchCurrentSemester(catalog)
                        ?? catalog.FirstOrDefault(option => option.Id == syllabus.DefaultId)?.Id
                        ?? catalog.FirstOrDefault(option => option.Id == defaultSemesterId)?.Id
                        ?? catalog.FirstOrDefault(option => option.Selected)?.Id
                        ?? catalog[0].Id;
                    semesters = catalog
                        .Select(option => new ExamSemesterOption(
                            option.Id, option.Label, option.Id == defaultSemesterId))
                        .ToList();
                }
            }
            catch
            {
                // 学期目录读取失败时仍保留考试页原有的学期选项，不阻断考试查询。
            }
            if (string.IsNullOrWhiteSpace(semesterId))
            {
                semesterId = defaultSemesterId;
            }
        }

        var detailMarker = "_=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var query = new List<string>
        {
            "examBatch.id=" + Uri.EscapeDataString(string.IsNullOrWhiteSpace(batchId) ? "0" : batchId),
            detailMarker,
        };
        if (!string.IsNullOrWhiteSpace(semesterId))
        {
            query.Insert(0, "semester.id=" + Uri.EscapeDataString(semesterId));
        }
        var detailUrl = DetailUrl + "?" + string.Join("&", query);
        if (!await NavigateAndWaitAsync(core, detailUrl, cancellationToken))
        {
            throw new ExamFetchException("考试明细页加载超时，请确认统一身份会话仍然有效。");
        }

        await Task.Delay(800, cancellationToken);
        var detailTables = await ReadTablesAsync(core);
        return new ExamFetchResult
        {
            Exams = ParseExamTable(detailTables) ?? [],
            Semesters = semesters,
            Batches = batches,
            DefaultSemesterId = defaultSemesterId,
        };
    }

    private static async Task<bool> NavigateAndWaitAsync(
        CoreWebView2 core,
        string url,
        CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args) =>
            completion.TrySetResult(args.IsSuccess);

        core.NavigationCompleted += OnNavigationCompleted;
        try
        {
            core.Navigate(url);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            try
            {
                return await completion.Task.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return false;
            }
        }
        finally
        {
            core.NavigationCompleted -= OnNavigationCompleted;
        }
    }

    private static async Task<List<List<List<string>>>> ReadTablesAsync(CoreWebView2 core)
    {
        var raw = await core.ExecuteScriptAsync(ReadTablesScript);
        var jsonString = DecodeString(raw);
        if (string.IsNullOrWhiteSpace(jsonString)) return [];
        return JsonSerializer.Deserialize<List<List<List<string>>>>(jsonString) ?? [];
    }

    private static async Task<(
        List<ExamSemesterOption> Semesters,
        List<ExamBatchOption> Batches,
        string? DefaultSemesterId)> ReadOptionsAsync(CoreWebView2 core)
    {
        try
        {
            var raw = await core.ExecuteScriptAsync(ReadOptionsScript);
            var json = DecodeString(raw);
            if (string.IsNullOrWhiteSpace(json)) return ([], [], null);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var semesters = new List<ExamSemesterOption>();
            var batches = new List<ExamBatchOption>();
            if (root.TryGetProperty("semesters", out var semestersElement))
            {
                foreach (var option in semestersElement.EnumerateArray())
                {
                    semesters.Add(new ExamSemesterOption(
                        option.GetProperty("id").GetString() ?? string.Empty,
                        option.GetProperty("label").GetString() ?? string.Empty,
                        option.TryGetProperty("selected", out var selected) &&
                        selected.ValueKind == JsonValueKind.True));
                }
            }
            if (root.TryGetProperty("batches", out var batchesElement))
            {
                foreach (var option in batchesElement.EnumerateArray())
                {
                    batches.Add(new ExamBatchOption(
                        option.GetProperty("id").GetString() ?? string.Empty,
                        option.GetProperty("label").GetString() ?? string.Empty,
                        option.TryGetProperty("selected", out var selected) &&
                        selected.ValueKind == JsonValueKind.True));
                }
            }
            var defaultSemesterId = root.TryGetProperty("defaultSemesterId", out var defaultElement) &&
                                    defaultElement.ValueKind == JsonValueKind.String
                ? defaultElement.GetString()
                : null;
            return (semesters, batches, defaultSemesterId);
        }
        catch
        {
            return ([], [], null);
        }
    }

    private static List<ExamEntry>? ParseExamTable(List<List<List<string>>> tables)
    {
        foreach (var table in tables)
        {
            var headers = FindHeaderRow(table);
            if (headers is null) continue;
            var exams = new List<ExamEntry>();
            var passedHeader = false;
            foreach (var row in table)
            {
                if (!passedHeader)
                {
                    if (ReferenceEquals(row, headers)) passedHeader = true;
                    continue;
                }
                if (row.Count == 0 || row[0] == "课程序号") continue;
                var data = RowData(headers, row);
                var sequence = data.GetValueOrDefault("课程序号", string.Empty);
                var name = data.GetValueOrDefault("课程名称", string.Empty);
                if (string.IsNullOrWhiteSpace(sequence) && string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }
                exams.Add(new ExamEntry(
                    sequence,
                    name,
                    data.GetValueOrDefault("考试类别", string.Empty),
                    data.GetValueOrDefault("考试日期", string.Empty),
                    data.GetValueOrDefault("考试安排", string.Empty),
                    data.GetValueOrDefault("考试地点", string.Empty),
                    data.GetValueOrDefault("考场座位号", string.Empty),
                    data.GetValueOrDefault("考试情况", string.Empty),
                    data.GetValueOrDefault("其它说明", string.Empty)));
            }
            exams.Sort((left, right) =>
            {
                if (left.IsScheduled != right.IsScheduled)
                {
                    return left.IsScheduled ? -1 : 1;
                }
                return string.CompareOrdinal(left.ExamDate, right.ExamDate);
            });
            return exams;
        }
        return null;
    }

    private static List<string>? FindHeaderRow(List<List<string>> table)
    {
        string[] required = ["课程序号", "课程名称", "考试日期", "考场座位号"];
        foreach (var row in table)
        {
            if (required.All(row.Contains)) return row;
        }
        return null;
    }

    private static Dictionary<string, string> RowData(
        List<string> headers,
        List<string> values)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < headers.Count; index++)
        {
            data[headers[index]] = index < values.Count ? values[index] : string.Empty;
        }
        return data;
    }

    public static string? MatchCurrentSemester(IReadOnlyList<ExamSemesterOption> semesters)
    {
        var now = DateTime.Now;
        var startYear = now.Month >= 8 ? now.Year : now.Year - 1;
        var term = now.Month >= 8 || now.Month <= 2 ? 1 : 2;
        var academicYear = $"{startYear}-{startYear + 1}";
        foreach (var option in semesters)
        {
            var label = option.Label
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace("\u3000", string.Empty, StringComparison.Ordinal)
                .Replace("第", string.Empty, StringComparison.Ordinal)
                .Replace("一学期", "1学期", StringComparison.Ordinal)
                .Replace("二学期", "2学期", StringComparison.Ordinal)
                .Replace("学期一", "学期1", StringComparison.Ordinal)
                .Replace("学期二", "学期2", StringComparison.Ordinal);
            var matchesTerm =
                label.Contains($"学年{term}学期", StringComparison.Ordinal) ||
                label.Contains($"学期{term}", StringComparison.Ordinal) ||
                label.Contains($"学年{term}", StringComparison.Ordinal);
            if (label.Contains(academicYear, StringComparison.Ordinal) && matchesTerm)
            {
                return option.Id;
            }
        }
        return null;
    }

    private static string? DecodeString(string raw)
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
