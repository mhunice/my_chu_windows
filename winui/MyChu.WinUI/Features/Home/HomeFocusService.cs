using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Controls;
using MyChu_WinUI.Features.AcademicExams;
using MyChu_WinUI.Features.AcademicSchedule;
using MyChu_WinUI.Features.Chaoxing;
using MyChu_WinUI.Features.PortalNotices;
using MyChu_WinUI.Features.PortalPersonal;
using MyChu_WinUI.Features.TronclassPortal;
using MyChu_WinUI.Features.TronclassRollcall;
using MyChu_WinUI.Features.Zhihuishu;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.Home;

public enum HomeFocusKind
{
    Rollcall,
    Todo,
    CampusNotice,
    Exam,
    DataChange,
    ServiceAlert,
    ImportantReminder,
    PublicHoliday,
    Mail,
    Chaoxing,
    Zhihuishu,
}

public enum HomeFocusPriority
{
    P0,
    P1,
    P2,
    P3,
}

public enum HomeFocusDestination
{
    None,
    Rollcall,
    Schedule,
    Exams,
    Todo,
    Notices,
    Chaoxing,
    Zhihuishu,
    Calendar,
    Mail,
}

public sealed record HomeFocusItem(
    string Id,
    HomeFocusKind Kind,
    string Title,
    string Subtitle,
    string? TertiaryText,
    HomeFocusPriority Priority,
    DateTimeOffset? EventTime,
    DateTimeOffset CreatedAt,
    string Source,
    HomeFocusDestination Destination);

public sealed record HomeFocusSnapshot(
    IReadOnlyList<HomeFocusItem> Items,
    DateTimeOffset FetchedAt,
    bool HasError);

/// <summary>
/// 首页"焦点"聚合：考试、畅课待办/点名、明日早八、校园公告、学习通、智慧树，
/// 按优先级、类型配额与时间排序后取前 3 条。
/// </summary>
public sealed class HomeFocusService
{
    private static readonly TimeSpan Horizon = TimeSpan.FromDays(7);
    private static readonly TimeSpan TodoHorizon = TimeSpan.FromHours(72);
    private static readonly TimeSpan OverdueWindow = TimeSpan.FromHours(24);

    private static readonly string[] PeriodTimes =
    [
        "08:30–09:15", "09:20–10:05", "10:25–11:10", "11:15–12:00",
        "14:00–14:45", "14:50–15:35", "15:55–16:40", "16:45–17:30",
        "19:00–19:45", "19:50–20:35", "20:40–21:25",
    ];

    private static readonly Dictionary<HomeFocusKind, int> TypeCaps = new()
    {
        [HomeFocusKind.CampusNotice] = 1,
        [HomeFocusKind.Mail] = 1,
        [HomeFocusKind.Chaoxing] = 2,
        [HomeFocusKind.Zhihuishu] = 2,
    };

    private readonly EamsExamFetcher _exams = new();
    private bool _examCatalogLoaded;
    private readonly TronclassPortalService _tronclass = new();
    private readonly MobileCampusNoticeService _notices = new();
    private readonly TronclassRollcallService _rollcall = new();
    private readonly PersonalScheduleStore _personalStore = new();
    private readonly PublicHolidayService _holidays = new();
    private readonly PortalPersonalService _portalPersonal = new();

    public async Task<HomeFocusSnapshot> LoadAsync(
        WebView2? examWebView, WebView2? tronclassWebView, WebView2? portalWebView, bool force, CancellationToken token)
    {
        var now = East8Time.NowWall;
        var nowInstant = East8Time.ToInstant(now);
        var candidates = new List<HomeFocusItem>();
        var hasError = false;

        var earlyTask = LoadEarlyClassAsync(now, nowInstant);
        var examTask = examWebView is null
            ? Task.FromResult<(List<HomeFocusItem> Items, bool Error)>(([], false))
            : CaptureAsync(() => LoadExamsAsync(examWebView, now, nowInstant, token));
        var noticeTask = CaptureAsync(() => LoadNoticesAsync(now, nowInstant, token));
        var chaoxingTask = CaptureAsync(() => LoadChaoxingAsync(now, nowInstant, force, token));
        var zhihuishuTask = CaptureAsync(() => LoadZhihuishuAsync(now, nowInstant, force, token));
        var holidayTask = CaptureAsync(() => LoadPublicHolidaysAsync(now, nowInstant, force, token));
        var mailTask = portalWebView is null
            ? Task.FromResult<(List<HomeFocusItem> Items, bool Error)>(([], false))
            : CaptureAsync(() => LoadMailAsync(portalWebView, nowInstant, force, token));
        await Task.WhenAll(earlyTask, examTask, noticeTask, chaoxingTask, zhihuishuTask, holidayTask, mailTask);

        var early = await earlyTask;
        if (early is not null) candidates.Add(early);
        var exams = await examTask;
        hasError |= exams.Error;
        candidates.AddRange(exams.Items);
        var notices = await noticeTask;
        hasError |= notices.Error;
        candidates.AddRange(notices.Items);
        var chaoxing = await chaoxingTask;
        hasError |= chaoxing.Error;
        candidates.AddRange(chaoxing.Items);
        var zhihuishu = await zhihuishuTask;
        hasError |= zhihuishu.Error;
        candidates.AddRange(zhihuishu.Items);
        var holidays = await holidayTask;
        hasError |= holidays.Error;
        candidates.AddRange(holidays.Items);
        var mail = await mailTask;
        hasError |= mail.Error;
        candidates.AddRange(mail.Items);

        if (tronclassWebView is not null)
        {
            var todos = await CaptureAsync(() => LoadTodosAsync(tronclassWebView, now, nowInstant, token));
            hasError |= todos.Error;
            candidates.AddRange(todos.Items);
            var rollcalls = await CaptureAsync(() => LoadRollcallsAsync(tronclassWebView, nowInstant, token));
            hasError |= rollcalls.Error;
            candidates.AddRange(rollcalls.Items);
        }

        var unique = Deduplicate(candidates);
        var capped = ApplyTypeCaps(unique);
        capped.Sort(Compare);
        return new HomeFocusSnapshot(capped.Take(3).ToList(), nowInstant, hasError);
    }

    private static async Task<(List<HomeFocusItem> Items, bool Error)> CaptureAsync(
        Func<Task<List<HomeFocusItem>>> loader)
    {
        try
        {
            return (await loader(), false);
        }
        catch
        {
            return ([], true);
        }
    }

    // ---------- 明日早八 ----------

    private async Task<HomeFocusItem?> LoadEarlyClassAsync(DateTime now, DateTimeOffset nowInstant)
    {
        if (now.Hour < 21) return null;
        try
        {
            var schedule = await ScheduleStore.LoadAsync();
            if (schedule is null) return null;
            var (entries, deleted) = await _personalStore.LoadAsync(schedule.SemesterId);
            schedule = schedule.WithPersonal(entries, deleted);
            var currentWeek = AcademicTermCalendar.CurrentWeek(schedule);
            var tomorrow = now.Date.AddDays(1);
            var weekday = ((int)tomorrow.DayOfWeek + 6) % 7 + 1;
            int? tomorrowWeek = currentWeek;
            if (currentWeek is not null && weekday == 1) tomorrowWeek = currentWeek + 1;
            var first = schedule.EffectiveEntries()
                .Where(entry => entry.Weekday == weekday &&
                                (tomorrowWeek is null || entry.Weeks.Count == 0 ||
                                 entry.Weeks.Contains(tomorrowWeek.Value)))
                .OrderBy(entry => entry.StartPeriod)
                .ThenBy(entry => entry.EndPeriod)
                .FirstOrDefault();
            if (first is null || first.StartPeriod != 1) return null;
            var startText = first.StartPeriod >= 1 && first.StartPeriod <= PeriodTimes.Length
                ? PeriodTimes[first.StartPeriod - 1].Split('–')[0]
                : "08:30";
            var startTime = ParseClock(startText) ?? new TimeSpan(8, 30, 0);
            var tertiary = first.Location.Trim().Length > 0
                ? $"{startText} · {first.Location.Trim()}"
                : startText;
            return new HomeFocusItem(
                $"early-class:{tomorrow:yyyy-MM-dd}:{first.SourceId}",
                HomeFocusKind.ServiceAlert,
                "明日早八",
                $"第{first.StartPeriod}-{first.EndPeriod}节 {first.CourseName}",
                tertiary,
                HomeFocusPriority.P1,
                East8Time.ToInstant(tomorrow + startTime),
                nowInstant,
                "课表",
                HomeFocusDestination.Schedule);
        }
        catch
        {
            return null;
        }
    }

    private static TimeSpan? ParseClock(string text) =>
        TimeSpan.TryParseExact(text, @"hh\:mm", CultureInfo.InvariantCulture, out var time) ? time : null;

    // ---------- 考试 ----------

    private async Task<List<HomeFocusItem>> LoadExamsAsync(
        WebView2 webView, DateTime now, DateTimeOffset nowInstant, CancellationToken token)
    {
        // 每次启动后台静默刷新一次学期目录与当前学期考试，并写入本地缓存；
        // 用户是否打开考试页都不影响缓存更新。
        var refreshOptions = !_examCatalogLoaded;
        var result = await _exams.FetchAsync(webView, null, null, refreshOptions, token);
        if (refreshOptions && result.Semesters.Count > 0)
        {
            _examCatalogLoaded = true;
            await ExamCache.SaveCatalogAsync(
                result.Semesters, result.Batches, result.DefaultSemesterId);
            var semesterId = result.DefaultSemesterId
                ?? result.Semesters.FirstOrDefault(option => option.Selected)?.Id
                ?? result.Semesters.FirstOrDefault()?.Id;
            if (!string.IsNullOrWhiteSpace(semesterId))
            {
                await ExamCache.SaveExamsAsync(semesterId, null, result.Exams);
            }
        }
        var windowEnd = nowInstant.Add(Horizon);
        var items = new List<HomeFocusItem>();
        var reminders = new List<(string Id, string Title, string Body, DateTimeOffset At)>();
        foreach (var exam in result.Exams)
        {
            var explicitStart = ExamTime.Start(exam, requireExplicitTime: true);
            var start = explicitStart ?? ExamTime.Start(exam);
            if (start is null) continue;
            var startInstant = East8Time.ToInstant(start.Value);
            var endInstant = East8Time.ToInstant(ExamTime.End(exam, start.Value));
            var title = exam.CourseName.Length > 0 ? exam.CourseName : exam.CourseSequence;
            var location = exam.Location.Trim();
            reminders.Add((
                $"exam:{exam.CourseSequence}:{exam.ExamDate}",
                title,
                location.Length > 0 ? $"{start.Value:MM-dd HH:mm} · {location}" : $"{start.Value:MM-dd HH:mm}",
                startInstant));
            if (endInstant <= nowInstant || startInstant > windowEnd) continue;
            var subtitleParts = new List<string>
            {
                ActionDeadline(start.Value, now, includeTime: explicitStart is not null),
            };
            if (exam.Location.Trim().Length > 0) subtitleParts.Add(exam.Location.Trim());
            items.Add(new HomeFocusItem(
                $"exam:{exam.CourseSequence}:{exam.ExamDate}",
                HomeFocusKind.Exam,
                title,
                string.Join(" · ", subtitleParts),
                null,
                HomeFocusPriority.P1,
                startInstant,
                startInstant,
                "教务",
                HomeFocusDestination.Exams));
        }
        ReminderEngine.RegisterExamEvents(reminders);
        return items;
    }

    // ---------- 畅课待办 / 点名 ----------

    private async Task<List<HomeFocusItem>> LoadTodosAsync(
        WebView2 webView, DateTime now, DateTimeOffset nowInstant, CancellationToken token)
    {
        var todos = await _tronclass.FetchTodosAsync(webView, token);
        var windowEnd = nowInstant.Add(TodoHorizon);
        var overdueStart = nowInstant.Subtract(OverdueWindow);
        var items = new List<HomeFocusItem>();
        var reminders = new List<(string Id, string Title, string Body, DateTimeOffset At)>();
        foreach (var todo in todos)
        {
            var end = East8Time.Parse(todo.EndTime);
            if (end is null || todo.SubmitRate >= 100) continue;
            var endInstant = East8Time.ToInstant(end.Value);
            reminders.Add((
                $"todo:{todo.Id}",
                todo.Title,
                todo.CourseName.Trim().Length > 0
                    ? $"{end.Value:MM-dd HH:mm} 截止 · {todo.CourseName.Trim()}"
                    : $"{end.Value:MM-dd HH:mm} 截止",
                endInstant));
            if (endInstant < overdueStart || endInstant > windowEnd) continue;
            var deadline = ActionDeadline(end.Value, now);
            var subtitle = todo.CourseName.Trim().Length > 0
                ? $"{deadline} · {HomeActivityLabel(todo.CourseName)}"
                : deadline;
            var within24 = endInstant <= nowInstant.AddHours(24);
            items.Add(new HomeFocusItem(
                $"todo:{todo.Id}",
                HomeFocusKind.Todo,
                todo.Title,
                subtitle,
                null,
                endInstant <= nowInstant || within24 ? HomeFocusPriority.P0 : HomeFocusPriority.P1,
                endInstant,
                endInstant,
                "畅课",
                HomeFocusDestination.Todo));
        }
        ReminderEngine.RegisterDeadlineEvents(reminders);
        return items;
    }

    private async Task<List<HomeFocusItem>> LoadRollcallsAsync(
        WebView2 webView, DateTimeOffset nowInstant, CancellationToken token)
    {
        var calls = await _rollcall.FetchActiveAsync(webView, token);
        if (calls.Count == 0) return [];
        var first = calls[0];
        var title = calls.Count == 1 ? first.TypeLabel : $"{calls.Count} 项待应答点名";
        var parts = new List<string>();
        if (calls.Count == 1 && first.CourseTitle.Length > 0) parts.Add(first.CourseTitle);
        if (calls.Count > 1) parts.Add("选择课程完成应答");
        return
        [
            new HomeFocusItem(
                "rollcall:active",
                HomeFocusKind.Rollcall,
                title,
                string.Join(" · ", parts),
                null,
                HomeFocusPriority.P0,
                null,
                nowInstant,
                "畅课",
                HomeFocusDestination.Rollcall),
        ];
    }

    // ---------- 校园公告 ----------

    private async Task<List<HomeFocusItem>> LoadNoticesAsync(
        DateTime now, DateTimeOffset nowInstant, CancellationToken token)
    {
        var notices = await _notices.FetchListPageAsync(1, null, null, 10, token);
        return notices
            .OrderByDescending(notice => NoticeTime(notice, now))
            .Select(notice => new HomeFocusItem(
                $"notice:{notice.Id}",
                HomeFocusKind.CampusNotice,
                notice.Title,
                notice.Department,
                FormatNoticeTime(notice.PublishedAt),
                HomeFocusPriority.P3,
                null,
                East8Time.ToInstant(NoticeTime(notice, now)),
                "校园通知",
                HomeFocusDestination.Notices))
            .ToList();
    }

    // ---------- 学习通 ----------

    private async Task<List<HomeFocusItem>> LoadChaoxingAsync(
        DateTime now, DateTimeOffset nowInstant, bool force, CancellationToken token)
    {
        var session = ChaoxingSession.Instance;
        await session.InitializeAsync();
        if (!session.State.HasIdentity) return [];
        var assignments = await session.LoadSectionAsync(
            ChaoxingSection.Assignments, force, false, null, token);
        var exams = await session.LoadSectionAsync(
            ChaoxingSection.Exams, force, false, null, token);
        var items = new List<HomeFocusItem>();
        CollectChaoxing(assignments.Data, ChaoxingSection.Assignments, now, nowInstant, items);
        CollectChaoxing(exams.Data, ChaoxingSection.Exams, now, nowInstant, items);
        return items.OrderBy(item => item.EventTime).ToList();
    }

    private static void CollectChaoxing(ChaoxingPageData? page, ChaoxingSection section,
        DateTime now, DateTimeOffset nowInstant, List<HomeFocusItem> target)
    {
        if (page is null) return;
        var cutoff = nowInstant.Add(Horizon);
        foreach (var item in page.Items)
        {
            if (!item.NeedsAction || item.At is not { } due) continue;
            if (due < nowInstant || due > cutoff) continue;
            var wall = due.ToOffset(East8Time.Offset).DateTime;
            var prefix = item.TimeQuality == ChaoxingTimeQuality.Exact ? "" : "约 ";
            target.Add(new HomeFocusItem(
                $"chaoxing:{section}:{item.Id}",
                HomeFocusKind.Chaoxing,
                item.Title,
                item.CourseName,
                $"{prefix}{ActionDeadline(wall, now)} 截止",
                due - nowInstant <= TimeSpan.FromHours(24) ? HomeFocusPriority.P1 : HomeFocusPriority.P2,
                due,
                nowInstant,
                section == ChaoxingSection.Exams ? "学习通考试" : "学习通作业",
                HomeFocusDestination.Chaoxing));
        }
    }

    // ---------- 智慧树 ----------

    private async Task<List<HomeFocusItem>> LoadZhihuishuAsync(
        DateTime now, DateTimeOffset nowInstant, bool force, CancellationToken token)
    {
        var session = ZhihuishuSession.Instance;
        await session.InitializeAsync();
        if (!session.IsSignedIn) return [];
        var assignments = await session.LoadSectionAsync(ZhihuishuSection.Assignments, force);
        var exams = await session.LoadSectionAsync(ZhihuishuSection.Exams, force);
        var items = new List<HomeFocusItem>();
        CollectZhihuishu(assignments.Data?.Tasks, now, nowInstant, items);
        CollectZhihuishu(exams.Data?.Tasks, now, nowInstant, items);
        return items.OrderBy(item => item.EventTime).ToList();
    }

    private static void CollectZhihuishu(IReadOnlyList<ZhihuishuTaskItem>? tasks,
        DateTime now, DateTimeOffset nowInstant, List<HomeFocusItem> target)
    {
        if (tasks is null) return;
        var cutoff = nowInstant.Add(Horizon);
        foreach (var task in tasks)
        {
            if (!task.NeedsAction || task.DueAt is not { } due) continue;
            if (due < nowInstant || due > cutoff) continue;
            var wall = due.ToOffset(East8Time.Offset).DateTime;
            target.Add(new HomeFocusItem(
                $"zhihuishu:{task.Id}",
                HomeFocusKind.Zhihuishu,
                task.Title,
                task.CourseName,
                $"{ActionDeadline(wall, now)} 截止",
                due - nowInstant <= TimeSpan.FromHours(24) ? HomeFocusPriority.P1 : HomeFocusPriority.P2,
                due,
                nowInstant,
                task.IsExam ? "智慧树考试" : "智慧树作业",
                HomeFocusDestination.Zhihuishu));
        }
    }

    // ---------- 公共节假日 ----------

    private async Task<List<HomeFocusItem>> LoadPublicHolidaysAsync(
        DateTime now, DateTimeOffset nowInstant, bool force, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(now);
        var days = await _holidays.LoadRangeAsync(today, today.AddDays(1), force, token);
        return PublicHolidayFocus.Build(days, now)
            .Select(item => new HomeFocusItem(
                item.Id,
                HomeFocusKind.PublicHoliday,
                item.Title,
                item.Subtitle,
                null,
                HomeFocusPriority.P1,
                East8Time.ToInstant(item.Date.ToDateTime(TimeOnly.MinValue)),
                nowInstant,
                "公共节假日",
                HomeFocusDestination.Calendar))
            .ToList();
    }
    // ---------- 校园邮箱未读 ----------

    private async Task<List<HomeFocusItem>> LoadMailAsync(
        WebView2 webView, DateTimeOffset nowInstant, bool force, CancellationToken token)
    {
        await _portalPersonal.EnsurePageAsync(webView, token);
        var data = await _portalPersonal.FetchPersonalDataAsync(webView, force, token);
        if (!data.TryGetValue(PortalInfoKind.Email, out var email)) return [];
        if (!int.TryParse(email.HomeValue, out var unread) || unread <= 0) return [];
        return
        [
            new HomeFocusItem(
                "mail:unread",
                HomeFocusKind.Mail,
                $"校园邮箱有 {unread} 封未读",
                string.Empty,
                null,
                HomeFocusPriority.P2,
                null,
                nowInstant,
                "校园邮箱",
                HomeFocusDestination.Mail),
        ];
    }

    // ---------- 去重 / 配额 / 排序 ----------

    private static List<HomeFocusItem> Deduplicate(List<HomeFocusItem> items)
    {
        var result = new List<HomeFocusItem>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (!ids.Add(item.Id)) continue;
            if (item.Kind == HomeFocusKind.CampusNotice &&
                result.Any(existing => existing.Title == item.Title)) continue;
            result.Add(item);
        }
        return result;
    }

    private static List<HomeFocusItem> ApplyTypeCaps(List<HomeFocusItem> items)
    {
        var counts = new Dictionary<HomeFocusKind, int>();
        var result = new List<HomeFocusItem>();
        foreach (var item in items)
        {
            var count = counts.GetValueOrDefault(item.Kind);
            if (TypeCaps.TryGetValue(item.Kind, out var cap) && count >= cap) continue;
            counts[item.Kind] = count + 1;
            result.Add(item);
        }
        return result;
    }

    private static int Compare(HomeFocusItem left, HomeFocusItem right)
    {
        var priority = left.Priority.CompareTo(right.Priority);
        if (priority != 0) return priority;
        if (left.EventTime is { } leftTime && right.EventTime is { } rightTime)
        {
            var time = leftTime.CompareTo(rightTime);
            if (time != 0) return time;
        }
        else if (left.EventTime is null && right.EventTime is not null) return 1;
        else if (left.EventTime is not null && right.EventTime is null) return -1;
        return right.CreatedAt.CompareTo(left.CreatedAt);
    }

    // ---------- 文本 ----------

    private static string ActionDeadline(DateTime time, DateTime now, bool includeTime = true)
    {
        var span = (time.Date - now.Date).Days;
        var label = span switch
        {
            0 => "今天",
            1 => "明天",
            _ => $"{time.Month}月{time.Day}日",
        };
        return includeTime ? $"{label} {time:HH:mm}" : label;
    }

    private static string HomeActivityLabel(string raw)
    {
        var text = raw.Trim();
        text = Regex.Replace(text,
            @"^\d{4}(暑期|寒假|春季学期|夏季学期|秋季学期|冬季学期|春|夏|秋|冬)?", "");
        text = Regex.Replace(text, "^全国大学生", "");
        return text.Length > 0 ? text : raw.Trim();
    }

    private static DateTime NoticeTime(PortalNotice notice, DateTime fallback) =>
        East8Time.Parse(notice.PublishedAt) ?? fallback;

    private static string FormatNoticeTime(string raw)
    {
        var parsed = East8Time.Parse(raw);
        return parsed is { } time
            ? time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : raw;
    }
}
