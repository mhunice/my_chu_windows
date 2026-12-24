using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.AcademicGrades;

public sealed class GradeFetchException : Exception
{
    public GradeFetchException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Reads the undergraduate grade history page through the authenticated
/// WebView2 session. The page is server-rendered; its tables are serialized
/// by JavaScript and parsed here, avoiding an unverified HTML parser port.
/// </summary>
public sealed class EamsGradeFetcher
{
    private const string GradeUrl =
        "http://bkjw.chd.edu.cn/eams/teach/grade/course/person!historyCourseGrade.action?projectType=MAJOR";
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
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

    public async Task<GradeReport> FetchAsync(
        WebView2 webView,
        CancellationToken cancellationToken)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        core.Navigate(GradeUrl);

        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var tables = await ReadTablesAsync(core);
                var report = TryParse(tables);
                if (report is not null) return report;
            }
            catch (Exception error) when (IsTransient(error) || error is JsonException)
            {
                // Navigation, login redirects and the EAMS script shell may
                // temporarily replace the document; keep polling.
            }
            await Task.Delay(PollInterval, cancellationToken);
        }

        throw new GradeFetchException("成绩页加载超时，请确认已登录教务系统后重试。");
    }

    private static async Task<List<List<List<string>>>> ReadTablesAsync(CoreWebView2 core)
    {
        var raw = await core.ExecuteScriptAsync(ReadTablesScript);
        if (string.IsNullOrWhiteSpace(raw) || raw == "null") return [];
        string? jsonString;
        using (var envelope = JsonDocument.Parse(raw))
        {
            if (envelope.RootElement.ValueKind != JsonValueKind.String) return [];
            jsonString = envelope.RootElement.GetString();
        }
        if (string.IsNullOrWhiteSpace(jsonString)) return [];
        return JsonSerializer.Deserialize<List<List<List<string>>>>(jsonString) ?? [];
    }

    private static GradeReport? TryParse(List<List<List<string>>> tables)
    {
        var summaryTable = FindTable(tables, ["学年度", "平均绩点"]);
        GradeEnrollmentSummary? enrollment = null;
        var terms = new List<GradeTermSummary>();
        var statisticsAt = string.Empty;

        if (summaryTable is not null)
        {
            foreach (var row in summaryTable)
            {
                if (row.Count >= 5 && Regex.IsMatch(row[0], @"^\d{4}-\d{4}$"))
                {
                    terms.Add(new GradeTermSummary(
                        row[0], row[1], row[2], row[3], row[4]));
                }
                else if (row.Count >= 4 && row[0] == "在校汇总")
                {
                    enrollment = new GradeEnrollmentSummary(row[1], row[2], row[3]);
                }
                else if (row.Count >= 1 && row[0].StartsWith("统计时间", StringComparison.Ordinal))
                {
                    statisticsAt = row[0].Replace("统计时间:", string.Empty)
                        .Replace("统计时间：", string.Empty)
                        .Trim();
                }
            }
        }

        var gradeTables = tables
            .Where(table => FindHeaderRow(table, ["课程代码", "课程名称"]) is not null)
            .ToList();
        if (gradeTables.Count == 0) return null;

        var major = ParseGradeTable(gradeTables[0], "主修");
        var minor = gradeTables.Count > 1
            ? ParseGradeTable(gradeTables[1], "辅修")
            : [];
        return new GradeReport
        {
            EnrollmentSummary = enrollment,
            TermSummaries = terms,
            MajorGrades = major,
            MinorGrades = minor,
            StatisticsAt = statisticsAt,
        };
    }

    private static List<CourseGrade> ParseGradeTable(
        List<List<string>> table,
        string scope)
    {
        var headers = FindHeaderRow(table, ["课程代码", "课程名称"]);
        if (headers is null) return [];
        var grades = new List<CourseGrade>();
        var passedHeader = false;
        foreach (var row in table)
        {
            if (!passedHeader)
            {
                if (ReferenceEquals(row, headers)) passedHeader = true;
                continue;
            }
            if (row.Count == 0 || row[0] == "学年学期") continue;
            var data = RowData(headers, row);
            var code = data.GetValueOrDefault("课程代码", string.Empty).Trim();
            var name = data.GetValueOrDefault("课程名称", string.Empty).Trim();
            if (code.Length == 0 && name.Length == 0) continue;
            grades.Add(new CourseGrade(
                scope,
                data.GetValueOrDefault("学年学期", string.Empty),
                data.GetValueOrDefault("课程序号", string.Empty),
                code,
                name,
                data.GetValueOrDefault("课程类别", string.Empty),
                data.GetValueOrDefault("学分", string.Empty),
                data.GetValueOrDefault("期中成绩", string.Empty),
                data.GetValueOrDefault("期末成绩", string.Empty),
                data.GetValueOrDefault("平时成绩", string.Empty),
                data.GetValueOrDefault("总评成绩", string.Empty),
                data.GetValueOrDefault("实验成绩", string.Empty),
                data.GetValueOrDefault("最终", string.Empty),
                data.GetValueOrDefault("绩点", string.Empty),
                data.GetValueOrDefault("补考成绩", string.Empty),
                data.GetValueOrDefault("是否重修", string.Empty),
                data.GetValueOrDefault("任课教师", string.Empty),
                data.GetValueOrDefault("成绩记分制", string.Empty),
                data.GetValueOrDefault("备注", string.Empty)));
        }
        return grades;
    }

    private static List<string>? FindHeaderRow(List<List<string>> table, string[] required)
    {
        foreach (var row in table)
        {
            if (required.All(header => row.Contains(header))) return row;
        }
        return null;
    }

    private static List<List<string>>? FindTable(
        List<List<List<string>>> tables,
        string[] required)
    {
        foreach (var table in tables)
        {
            if (FindHeaderRow(table, required) is not null) return table;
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

    private static bool IsTransient(Exception error) =>
        error is System.Runtime.InteropServices.COMException or InvalidOperationException;
}
