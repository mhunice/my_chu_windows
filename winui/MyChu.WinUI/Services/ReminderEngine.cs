using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using MyChu_WinUI.Features.AcademicSchedule;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace MyChu_WinUI.Services;

/// <summary>
/// 时间提醒调度（对照原版 TimeReminderService 的触发规则：trigger = 事件时间 − 提前量，
/// 事件身份 = id|开始时间，改提前量不会重复投递）。Windows 上使用 AppNotification。
/// </summary>
public static class ReminderEngine
{
    private static readonly int[] PeriodStartMinutes =
    [
        8 * 60 + 30, 9 * 60 + 20, 10 * 60 + 25, 11 * 60 + 15,
        14 * 60, 14 * 60 + 50, 15 * 60 + 55, 16 * 60 + 45,
        19 * 60, 19 * 60 + 50, 20 * 60 + 40,
    ];

    private static readonly object Gate = new();
    private static readonly List<(string Id, string Title, string Body, DateTimeOffset At)> ExamEvents = [];
    private static readonly List<(string Id, string Title, string Body, DateTimeOffset At)> DeadlineEvents = [];
    private static readonly HashSet<string> Notified = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim CheckGate = new(1, 1);
    private static CancellationTokenSource? _cts;
    private static bool _registered;

    public static void Start()
    {
        if (_cts is not null) return;
        try
        {
            if (AppNotificationManager.IsSupported())
            {
                AppNotificationManager.Default.Register();
                _registered = true;
            }
        }
        catch
        {
            // 原生通知注册失败时仍保留轮询，Show 会自动使用经典通知 Toast。
        }
        var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        _ = Task.Run(() => LoopAsync(cancellation.Token));
    }

    public static void Stop()
    {
        var cancellation = Interlocked.Exchange(ref _cts, null);
        cancellation?.Cancel();
        // The polling loop owns its cancellation token until it observes cancel.
        if (_registered)
        {
            try { AppNotificationManager.Default.Unregister(); } catch { }
            _registered = false;
        }
    }

    public static void RegisterExamEvents(
        IReadOnlyList<(string Id, string Title, string Body, DateTimeOffset At)> events)
    {
        lock (Gate)
        {
            ExamEvents.Clear();
            ExamEvents.AddRange(events);
        }
        _ = CheckAsync();
    }

    public static void RegisterDeadlineEvents(
        IReadOnlyList<(string Id, string Title, string Body, DateTimeOffset At)> events)
    {
        lock (Gate)
        {
            DeadlineEvents.Clear();
            DeadlineEvents.AddRange(events);
        }
        _ = CheckAsync();
    }

    private static async Task LoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await CheckAsync();
            }
            catch
            {
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static async Task CheckAsync()
    {
        await CheckGate.WaitAsync();
        try
        {
            var settings = await ReminderSettingsStore.LoadAsync();
            var now = DateTimeOffset.UtcNow;
            var events = await BuildCourseEventsAsync(settings);
            lock (Gate)
            {
                if (settings.ExamEnabled) events.AddRange(ExamEvents);
                if (settings.DeadlineEnabled) events.AddRange(DeadlineEvents);
            }
            foreach (var (id, title, body, at) in events)
            {
                var category = id.StartsWith("course:", StringComparison.Ordinal) ? "course"
                    : id.StartsWith("exam:", StringComparison.Ordinal) ? "exam"
                    : "deadline";
                var advance = category switch
                {
                    "course" => TimeSpan.FromMinutes(settings.CourseAdvanceMinutes),
                    "exam" => TimeSpan.FromHours(settings.ExamAdvanceHours),
                    _ => TimeSpan.FromHours(settings.DeadlineAdvanceHours),
                };
                if (category == "course" && !settings.CourseEnabled) continue;
                var trigger = at - advance;
                if (now < trigger || now >= at) continue;
                var key = $"{id}|{at.UtcDateTime:O}";
                lock (Gate)
                {
                    if (!Notified.Add(key)) continue;
                }
                Show(category, title, body);
            }
        }
        finally
        {
            CheckGate.Release();
        }
    }

    private static async Task<List<(string Id, string Title, string Body, DateTimeOffset At)>> BuildCourseEventsAsync(
        ReminderSettings settings)
    {
        var result = new List<(string Id, string Title, string Body, DateTimeOffset At)>();
        if (!settings.CourseEnabled) return result;
        try
        {
            var schedule = await ScheduleStore.LoadAsync();
            if (schedule is null || AcademicTermCalendar.StartOf(schedule) is not { } start) return result;
            var (entries, deleted) = await new PersonalScheduleStore().LoadAsync(schedule.SemesterId);
            var effective = schedule.WithPersonal(entries, deleted).EffectiveEntries();
            var today = DateOnly.FromDateTime(East8Time.NowWall);
            for (var offset = 0; offset <= 1; offset++)
            {
                var date = today.AddDays(offset);
                var week = WeekFor(date, start, schedule.MaxWeek);
                if (week is null) continue;
                var weekday = ((int)date.DayOfWeek + 6) % 7 + 1;
                foreach (var entry in effective)
                {
                    if (entry.Weekday != weekday) continue;
                    if (!PersonalScheduleRules.IsVisibleInWeek(entry.Weeks, entry.PracticeWeeks, week.Value)) continue;
                    if (entry.StartPeriod < 1 || entry.StartPeriod > PeriodStartMinutes.Length) continue;
                    var startWall = date.ToDateTime(TimeOnly.MinValue).AddMinutes(PeriodStartMinutes[entry.StartPeriod - 1]);
                    var location = entry.Location.Trim();
                    var body = string.IsNullOrEmpty(location)
                        ? $"{startWall:HH:mm} 开始"
                        : $"{startWall:HH:mm} 开始 · {location}";
                    result.Add((
                        $"course:{date:yyyy-MM-dd}:{entry.SourceId}",
                        string.IsNullOrWhiteSpace(entry.CourseName) ? "课程" : entry.CourseName,
                        body,
                        East8Time.ToInstant(startWall)));
                }
            }
        }
        catch
        {
            // 读取课表失败时不提醒。
        }
        return result;
    }

    private static int? WeekFor(DateOnly date, DateOnly start, int maxWeek)
    {
        var offset = date.DayNumber - start.DayNumber;
        if (offset < 0) return 1;
        var week = offset / 7 + 1;
        return week <= Math.Max(1, maxWeek) ? week : null;
    }

    private const string ToastAumid = "MyCHU.Windows.Client";

    private static void Show(string category, string title, string body)
    {
        try
        {
            var heading = category switch
            {
                "course" => "课前提醒",
                "exam" => "考试提醒",
                _ => "待办截止提醒",
            };
            if (AppNotificationManager.IsSupported())
            {
                if (!_registered)
                {
                    AppNotificationManager.Default.Register();
                    _registered = true;
                }
                var notification = new AppNotificationBuilder()
                    .AddText(heading)
                    .AddText(title)
                    .AddText(body)
                    .BuildNotification();
                AppNotificationManager.Default.Show(notification);
                return;
            }

            // 未打包 / 自包含版本在部分 Windows 环境下不支持 AppNotificationManager；
            // 使用系统自带的经典 Toast 通道，仍会在通知中心显示课前、考试与待办提醒。
            var xml = new XmlDocument();
            xml.LoadXml(
                "<toast><visual><binding template=\"ToastGeneric\">" +
                $"<text>{EscapeXml(heading)}</text>" +
                $"<text>{EscapeXml(title)}</text>" +
                $"<text>{EscapeXml(body)}</text>" +
                "</binding></visual></toast>");
            ToastNotificationManager.CreateToastNotifier(ToastAumid)
                .Show(new ToastNotification(xml));
        }
        catch
        {
            // 通知发送失败不影响其他提醒。
        }
    }

    private static string EscapeXml(string value) => value
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&apos;", StringComparison.Ordinal);
}
