using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml.Controls;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.AcademicSchedule;

public sealed class ShuweiScheduleImportException : Exception
{
    public ShuweiScheduleImportException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Drives an authenticated EAMS WebView2 page through the same course-table
/// flow as the Flutter Shuwei importer. The WebView remains visible while the
/// user completes a login or a CAS redirect; polling tolerates navigation.
/// </summary>
public sealed class ShuweiScheduleImporter
{
    private const string HomeUrl = "http://bkjw.chd.edu.cn/eams/home.action";
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SwitchSettleDelay = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan ImportTimeout = TimeSpan.FromMinutes(3);

    public async Task<AcademicScheduleImportResult> ImportAsync(
        WebView2 webView,
        string? requestedSemesterId,
        CancellationToken cancellationToken,
        bool administrativeClass = false)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        if (string.IsNullOrWhiteSpace(core.Source) ||
            !core.Source.StartsWith("http://bkjw.chd.edu.cn", StringComparison.OrdinalIgnoreCase))
        {
            core.Navigate(HomeUrl);
        }

        var deadline = DateTime.UtcNow + ImportTimeout;
        var navigationRequested = false;
        var submitGuardInstalled = false;
        var tableQuerySubmitted = false;
        DateTime? tableQueryAt = null;
        DateTime? contextSeenAt = null;
        IReadOnlyList<AcademicSemesterOption> semesters = [];
        var requestedSemester = requestedSemesterId?.Trim() ?? string.Empty;
        string? lastParseError = null;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!navigationRequested)
            {
                try
                {
                    navigationRequested = await EvaluateBoolAsync(core, ShuweiScripts.OpenCourseTable);
                }
                catch (Exception error) when (IsTransient(error))
                {
                    // The document is still navigating or the login page is up.
                }
            }

            ShuweiSemesterContext? context = null;
            try
            {
                context = ParseSemesterContext(
                    await EvaluateStringAsync(core, ShuweiScripts.SemesterContext));
                if (context is { Semesters.Count: > 0 })
                {
                    semesters = context.Semesters;
                }
            }
            catch (Exception error) when (IsTransient(error) || error is JsonException)
            {
                // The course-table fragment may still be inserting.
            }

            if (context is null)
            {
                await DelayAsync(cancellationToken);
                continue;
            }
            contextSeenAt ??= DateTime.UtcNow;

            if (!submitGuardInstalled)
            {
                submitGuardInstalled = true;
                try
                {
                    await core.ExecuteScriptAsync(ShuweiScripts.InstallSubmitGuard);
                }
                catch (Exception error) when (IsTransient(error))
                {
                }
            }

            if (contextSeenAt is { } seen &&
                DateTime.UtcNow - seen < SwitchSettleDelay)
            {
                await DelayAsync(cancellationToken);
                continue;
            }

            bool ready;
            try
            {
                ready = await EvaluateBoolAsync(core, ShuweiScripts.PageReady);
            }
            catch (Exception error) when (IsTransient(error))
            {
                ready = false;
            }
            if (!ready)
            {
                await DelayAsync(cancellationToken);
                continue;
            }

            if (!tableQuerySubmitted)
            {
                var targetSemester = requestedSemester.Length > 0
                    ? requestedSemester
                    : context.SemesterId;
                if (targetSemester.Length == 0)
                {
                    await DelayAsync(cancellationToken);
                    continue;
                }
                try
                {
                    tableQuerySubmitted = await EvaluateBoolAsync(
                        core,
                        ShuweiScripts.SelectSchedule(targetSemester, administrativeClass));
                    if (tableQuerySubmitted) tableQueryAt = DateTime.UtcNow;
                }
                catch (Exception error) when (IsTransient(error))
                {
                }
                await DelayAsync(cancellationToken);
                continue;
            }

            if (tableQueryAt is { } queryAt &&
                DateTime.UtcNow - queryAt < TimeSpan.FromMilliseconds(500))
            {
                await DelayAsync(cancellationToken);
                continue;
            }

            try
            {
                var tableReady = await EvaluateBoolAsync(core, ShuweiScripts.Table0Ready);
                if (!tableReady)
                {
                    await DelayAsync(cancellationToken);
                    continue;
                }
            }
            catch (Exception error) when (IsTransient(error))
            {
                await DelayAsync(cancellationToken);
                continue;
            }

            try
            {
                var source = await EvaluateStringAsync(core, ShuweiScripts.Table0);
                if (string.IsNullOrWhiteSpace(source))
                {
                    await DelayAsync(cancellationToken);
                    continue;
                }
                var resolvedSemesterId = requestedSemester.Length > 0
                    ? requestedSemester
                    : context.SemesterId;
                var optionLabel = semesters
                    .FirstOrDefault(semester => semester.Id == resolvedSemesterId)?.Label;
                var label = ResolveSemesterLabel(
                    requestedSemester,
                    context.SemesterLabel,
                    optionLabel ?? string.Empty);
                var schedule = ShuweiScheduleParser.Parse(
                    source,
                    resolvedSemesterId,
                    label);
                return new AcademicScheduleImportResult(schedule, semesters);
            }
            catch (Exception error)
            {
                lastParseError = error.Message;
                await DelayAsync(cancellationToken);
            }
        }

        throw new ShuweiScheduleImportException(
            string.IsNullOrEmpty(lastParseError)
                ? "教务系统课表加载超时，请确认已登录后重试。"
                : $"课表数据解析失败：{lastParseError}");
    }

    /// <summary>读取教务系统可选学期列表（不导入课表，用于切换学期）。</summary>
    public async Task<IReadOnlyList<AcademicSemesterOption>> FetchSemestersAsync(
        WebView2 webView,
        CancellationToken cancellationToken)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        if (string.IsNullOrWhiteSpace(core.Source) ||
            !core.Source.StartsWith("http://bkjw.chd.edu.cn", StringComparison.OrdinalIgnoreCase))
        {
            core.Navigate(HomeUrl);
        }
        var deadline = DateTime.UtcNow + ImportTimeout;
        var navigationRequested = false;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!navigationRequested)
            {
                try
                {
                    navigationRequested = await EvaluateBoolAsync(core, ShuweiScripts.OpenCourseTable);
                }
                catch (Exception error) when (IsTransient(error))
                {
                }
            }
            try
            {
                var context = ParseSemesterContext(
                    await EvaluateStringAsync(core, ShuweiScripts.SemesterContext));
                if (context is { Semesters.Count: > 0 }) return context.Semesters;
            }
            catch (Exception error) when (IsTransient(error) || error is JsonException)
            {
            }
            await DelayAsync(cancellationToken);
        }
        throw new ShuweiScheduleImportException("读取学期列表超时，请确认已登录教务系统后重试。");
    }

    private static async Task<bool> EvaluateBoolAsync(CoreWebView2 core, string script)
    {
        var raw = await core.ExecuteScriptAsync(script);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        try
        {
            using var document = JsonDocument.Parse(raw);
            return document.RootElement.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return raw.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<string?> EvaluateStringAsync(CoreWebView2 core, string script)
    {
        var raw = await core.ExecuteScriptAsync(script);
        if (string.IsNullOrWhiteSpace(raw) || raw == "null") return null;
        try
        {
            using var document = JsonDocument.Parse(raw);
            return document.RootElement.ValueKind switch
            {
                JsonValueKind.String => document.RootElement.GetString(),
                JsonValueKind.Object => document.RootElement.GetRawText(),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return raw;
        }
    }

    private static ShuweiSemesterContext? ParseSemesterContext(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
        var root = document.RootElement;
        var semesterId = ReadString(root, "semesterId").Trim();
        var semesterLabel = ReadString(root, "semesterLabel").Trim();
        var semesters = new List<AcademicSemesterOption>();
        if (root.TryGetProperty("semesters", out var rawSemesters) &&
            rawSemesters.ValueKind == JsonValueKind.Array)
        {
            foreach (var raw in rawSemesters.EnumerateArray())
            {
                if (raw.ValueKind != JsonValueKind.Object) continue;
                var id = ReadString(raw, "id").Trim();
                if (id.Length == 0) continue;
                var label = ReadString(raw, "label").Trim();
                if (label.Length == 0)
                {
                    var year = ReadString(raw, "schoolYear").Trim();
                    var name = ReadString(raw, "name").Trim();
                    label = year.Length == 0 || name.Length == 0
                        ? year + name
                        : $"{year}学年第{name}学期";
                }
                var selected = raw.TryGetProperty("selected", out var selectedValue) &&
                               selectedValue.ValueKind == JsonValueKind.True;
                semesters.Add(new AcademicSemesterOption(id, label, selected || id == semesterId));
            }
        }
        return new ShuweiSemesterContext(semesterId, semesterLabel, semesters);
    }

    private static string ResolveSemesterLabel(
        string requestedSemester,
        string contextLabel,
        string optionLabel)
    {
        if (requestedSemester.Length == 0) return contextLabel;
        if (optionLabel.Length > 0) return optionLabel;
        return contextLabel;
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool IsTransient(Exception error) =>
        error is System.Runtime.InteropServices.COMException or InvalidOperationException;

    private static Task DelayAsync(CancellationToken cancellationToken) =>
        Task.Delay(PollInterval, cancellationToken);
}
