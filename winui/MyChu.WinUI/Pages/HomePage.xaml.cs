using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Controls;
using MyChu_WinUI.Data;
using MyChu_WinUI.Features.AcademicCalendar;
using MyChu_WinUI.Features.AcademicExams;
using MyChu_WinUI.Features.AcademicGrades;
using MyChu_WinUI.Features.AcademicSchedule;
using MyChu_WinUI.Features.CampusMap;
using MyChu_WinUI.Features.Chaoxing;
using MyChu_WinUI.Features.ChargingPile;
using MyChu_WinUI.Features.Home;
using MyChu_WinUI.Features.PortalNotices;
using MyChu_WinUI.Features.PortalPersonal;
using MyChu_WinUI.Features.TronclassRollcall;
using MyChu_WinUI.Features.Zhihuishu;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

public sealed partial class HomePage : Page
{
    private static readonly string[] PeriodTimes =
    [
        "08:30–09:15", "09:20–10:05", "10:25–11:10", "11:15–12:00",
        "14:00–14:45", "14:50–15:35", "15:55–16:40", "16:45–17:30",
        "19:00–19:45", "19:50–20:35", "20:40–21:25",
    ];

    private readonly PersonalScheduleStore _personalStore = new();
    private readonly PortalPersonalService _portalService = new();
    private readonly HomeFocusService _focusService = new();

    private CancellationTokenSource? _loadCts;
    private int _loadGeneration;
    private HomeFocusSnapshot? _focusSnapshot;
    private string? _accountName;

    public HomePage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        BuildQuickAccess();
        _ = LoadAsync(force: false);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _loadGeneration++;
        _loadCts?.Cancel();
        base.OnNavigatedFrom(e);
    }

    private bool _wideLayout;
    private int _quickAccessColumns = 2;

    private void Scroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyAdaptiveLayout(e.NewSize.Width);
    }

    /// <summary>宽屏（≥1040）双栏：左侧问候/焦点/快捷入口，右侧今日课表；快捷入口列数随左侧宽度增加。</summary>
    private void ApplyAdaptiveLayout(double width)
    {
        var available = Math.Max(0, width - 72);
        var wide = available >= 1040;
        var leftWidth = wide ? (available - 24) * 3 / 5 : available;
        var columns = Math.Max(1, (int)Math.Floor(leftWidth / 320));

        if (wide != _wideLayout)
        {
            _wideLayout = wide;
            if (wide)
            {
                LeftColumn.Width = new GridLength(3, GridUnitType.Star);
                RightColumn.Width = new GridLength(2, GridUnitType.Star);
                MoveScheduleSection(RightStack, 0);
            }
            else
            {
                LeftColumn.Width = new GridLength(1, GridUnitType.Star);
                RightColumn.Width = new GridLength(0);
                MoveScheduleSection(LeftStack, 2);
            }
        }
        if (columns != _quickAccessColumns)
        {
            _quickAccessColumns = columns;
            BuildQuickAccess();
        }
    }

    private void MoveScheduleSection(Panel target, int index)
    {
        if (ScheduleSection.Parent is Panel current)
        {
            if (ReferenceEquals(current, target)) return;
            current.Children.Remove(ScheduleSection);
        }
        if (index >= target.Children.Count) target.Children.Add(ScheduleSection);
        else target.Children.Insert(index, ScheduleSection);
    }

    private async Task LoadAsync(bool force)
    {
        var generation = ++_loadGeneration;
        _loadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var token = cts.Token;

        RenderGreeting();
        _ = LoadScheduleAsync(generation, token);
        _ = LoadWeatherAsync(generation, token, force);

        try
        {
            var core = await CampusWebViewBootstrap.EnsureAsync(SessionCheckWebView);
            token.ThrowIfCancellationRequested();
            await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
        }
        if (generation != _loadGeneration || token.IsCancellationRequested) return;

        if (CampusAuthState.IsSignedIn)
        {
            _ = LoadAccountNameAsync(generation, token);
            _ = LoadFocusAsync(generation, token, force);
        }
        else
        {
            _focusSnapshot = null;
            RenderFocus([]);
        }
    }

    private void RenderGreeting()
    {
        var now = East8Time.NowWall;
        var greeting = now.Hour switch
        {
            >= 6 and < 12 => "早上好",
            >= 12 and < 14 => "中午好",
            >= 14 and < 18 => "下午好",
            _ => "晚上好",
        };
        GreetingText.Text = _accountName is { Length: > 0 } name
            ? $"{greeting}，{name}"
            : greeting;
        var weekdays = "日一二三四五六";
        DateLineText.Text = $"{now.Month}月{now.Day}日 星期{weekdays[(int)now.DayOfWeek]}";
    }

    // ---------- 账号姓名 ----------

    private async Task LoadAccountNameAsync(int generation, CancellationToken token)
    {
        try
        {
            var name = await _portalService.FetchDisplayNameAsync(PortalWebView, token);
            if (token.IsCancellationRequested || generation != _loadGeneration) return;
            if (name.Length == 0) return;
            _accountName = name;
            DispatcherQueue.TryEnqueue(RenderGreeting);
        }
        catch
        {
        }
    }

    // ---------- 天气 ----------

    private async Task LoadWeatherAsync(int generation, CancellationToken token, bool force)
    {
        try
        {
            var campuses = await CampusWeatherService.LoadCampusesAsync();
            if (campuses.Count == 0) return;
            var preferences = await PreferencesStore.LoadAsync();
            var campus = campuses.FirstOrDefault(item => item.Id == preferences.CampusId) ?? campuses[0];
            var weather = await CampusWeatherService.FetchAsync(campus, force);
            if (weather is null || generation != _loadGeneration) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                WeatherLineText.Text =
                    $"{CampusWeatherService.CampusShortLabel(weather.City)} · {weather.TemperatureLabel} · {weather.Label}";
                WeatherLineText.Visibility = Visibility.Visible;
            });
        }
        catch
        {
        }
    }

    // ---------- 今日课表 ----------

    private async Task LoadScheduleAsync(int generation, CancellationToken token)
    {
        AcademicSchedule? schedule;
        try
        {
            schedule = await ScheduleStore.LoadAsync();
            if (schedule is not null)
            {
                var (entries, deleted) = await _personalStore.LoadAsync(schedule.SemesterId);
                schedule = schedule.WithPersonal(entries, deleted);
            }
        }
        catch
        {
            schedule = null;
        }
        if (generation != _loadGeneration) return;
        DispatcherQueue.TryEnqueue(() => RenderSchedule(schedule));
    }

    private void RenderSchedule(AcademicSchedule? schedule)
    {
        TodayCoursesHost.Children.Clear();
        TodayEmptyText.Visibility = Visibility.Collapsed;
        TodayCountText.Text = string.Empty;
        if (schedule is null)
        {
            WeekLineText.Text = string.Empty;
            TodayEmptyText.Text = "尚未导入课表";
            TodayEmptyText.Visibility = Visibility.Visible;
            return;
        }
        var week = AcademicTermCalendar.CurrentWeek(schedule);
        WeekLineText.Text = week is { } currentWeek
            ? $"{schedule.SemesterLabel} · 第 {currentWeek} 周"
            : $"{schedule.SemesterLabel} · 非教学周";

        var east8 = East8Time.NowWall;
        var weekday = ((int)east8.DayOfWeek + 6) % 7 + 1;
        var entries = schedule.EffectiveEntries()
            .Where(entry => entry.Weekday == weekday &&
                            (week is null || entry.Weeks.Count == 0 || entry.Weeks.Contains(week.Value)))
            .OrderBy(entry => entry.StartPeriod)
            .ThenBy(entry => entry.EndPeriod)
            .ToList();
        TodayCountText.Text = $"共 {entries.Count} 节";
        if (entries.Count == 0)
        {
            TodayEmptyText.Text = "今天暂无课程安排";
            TodayEmptyText.Visibility = Visibility.Visible;
            return;
        }
        foreach (var entry in entries)
        {
            TodayCoursesHost.Children.Add(CreateCourseRow(entry));
        }
    }

    private FrameworkElement CreateCourseRow(AcademicScheduleEntry entry)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = FormatPeriodRange(entry.StartPeriod, entry.EndPeriod),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
        });
        var namePanel = new StackPanel { Spacing = 2 };
        namePanel.Children.Add(new TextBlock
        {
            Text = entry.CourseName,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        if (entry.Teacher.Length > 0)
        {
            namePanel.Children.Add(new TextBlock
            {
                Text = entry.Teacher,
                FontSize = 12,
                Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
            });
        }
        Grid.SetColumn(namePanel, 1);
        grid.Children.Add(namePanel);
        if (entry.Location.Length > 0)
        {
            var location = new TextBlock
            {
                Text = entry.Location,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 220,
                Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
            };
            Grid.SetColumn(location, 2);
            grid.Children.Add(location);
        }
        return grid;
    }

    private static string FormatPeriodRange(int startPeriod, int endPeriod)
    {
        var start = startPeriod >= 1 && startPeriod <= PeriodTimes.Length
            ? PeriodTimes[startPeriod - 1].Split('–')[0]
            : $"第{startPeriod}节";
        var end = endPeriod >= 1 && endPeriod <= PeriodTimes.Length
            ? PeriodTimes[endPeriod - 1].Split('–')[1]
            : $"第{endPeriod}节";
        return $"{start}–{end}";
    }

    // ---------- 焦点 ----------

    private async Task LoadFocusAsync(int generation, CancellationToken token, bool force)
    {
        try
        {
            var snapshot = await _focusService.LoadAsync(ExamWebView, TronclassWebView, FocusPortalWebView, force, token);
            if (token.IsCancellationRequested || generation != _loadGeneration) return;
            _focusSnapshot = snapshot;
            DispatcherQueue.TryEnqueue(() => RenderFocus(snapshot.Items));
        }
        catch
        {
        }
    }

    private void RenderFocus(IReadOnlyList<HomeFocusItem> items)
    {
        FocusHost.Children.Clear();
        if (items.Count == 0)
        {
            FocusSection.Visibility = Visibility.Collapsed;
            return;
        }
        FocusSection.Visibility = Visibility.Visible;
        foreach (var item in items)
        {
            var focus = item;
            var card = SettingCard.Create(
                FocusGlyph(focus.Kind), focus.Title, focus.Subtitle, focus.TertiaryText,
                () => NavigateFocus(focus));
            FocusHost.Children.Add(card);
        }
    }

    private static string FocusGlyph(HomeFocusKind kind) => kind switch
    {
        HomeFocusKind.Rollcall => "\uE7E7",
        HomeFocusKind.Todo => "\uE7C3",
        HomeFocusKind.CampusNotice => "\uE789",
        HomeFocusKind.Exam => "\uE787",
        HomeFocusKind.ServiceAlert => "\uE787",
        HomeFocusKind.PublicHoliday => "\uE787",
        HomeFocusKind.Mail => "\uE715",
        HomeFocusKind.Chaoxing => "\uE8F1",
        HomeFocusKind.Zhihuishu => "\uE7BE",
        _ => "\uE8A5",
    };

    private void NavigateFocus(HomeFocusItem item)
    {
        switch (item.Destination)
        {
            case HomeFocusDestination.Rollcall:
                Frame?.Navigate(typeof(RollcallPage));
                break;
            case HomeFocusDestination.Schedule:
                Frame?.Navigate(typeof(SchedulePage));
                break;
            case HomeFocusDestination.Exams:
                Frame?.Navigate(typeof(ExamsPage));
                break;
            case HomeFocusDestination.Todo:
                Frame?.Navigate(typeof(PortalPersonalPage));
                break;
            case HomeFocusDestination.Notices:
                Frame?.Navigate(typeof(NoticesPage));
                break;
            case HomeFocusDestination.Chaoxing:
                Frame?.Navigate(typeof(ChaoxingPage));
                break;
            case HomeFocusDestination.Zhihuishu:
                Frame?.Navigate(typeof(ZhihuishuPage));
                break;
            case HomeFocusDestination.Calendar:
                Frame?.Navigate(typeof(CalendarPage));
                break;
            case HomeFocusDestination.Mail:
                Frame?.Navigate(typeof(WebPage),
                    new MyChu_WinUI.Features.Wozaichangda.WebTarget("校园邮箱", "https://mail.chd.edu.cn/"));
                break;
        }
    }

    private async void BellButton_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 8, MinWidth = 340 };
        var items = _focusSnapshot?.Items ?? [];
        if (items.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "暂无提醒" });
        }
        else
        {
            foreach (var item in items)
            {
                var block = new StackPanel { Spacing = 2 };
                block.Children.Add(new TextBlock
                {
                    Text = item.Title,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                });
                if (item.Subtitle.Length > 0)
                {
                    block.Children.Add(new TextBlock
                    {
                        Text = item.Subtitle,
                        FontSize = 12,
                        Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
                        TextWrapping = TextWrapping.Wrap,
                    });
                }
                if (item.TertiaryText is { Length: > 0 } tertiary)
                {
                    block.Children.Add(new TextBlock
                    {
                        Text = tertiary,
                        FontSize = 12,
                        Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
                    });
                }
                panel.Children.Add(block);
            }
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "提醒",
            Content = panel,
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
    }

    // ---------- 快捷入口 ----------

    private void BuildQuickAccess()
    {
        QuickAccessHost.Children.Clear();
        QuickAccessHost.ColumnDefinitions.Clear();
        QuickAccessHost.RowDefinitions.Clear();
        var columns = Math.Max(1, _quickAccessColumns);
        for (var column = 0; column < columns; column++)
            QuickAccessHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var items = new (string Glyph, string Title, string Description, Action Go)[]
        {
            ("\uE787", "课表", "查看每周课程安排", () => Frame.Navigate(typeof(SchedulePage))),
            ("\uE8A5", "成绩", "查询成绩与绩点", () => Frame.Navigate(typeof(GradesPage))),
            ("\uE8FD", "考试安排", "考试时间与考场", () => Frame.Navigate(typeof(ExamsPage))),
            ("\uE707", "校园地图", "搜索楼宇与教室", () => Frame.Navigate(typeof(MapPage))),
            ("\uE7E7", "通知公告", "校园通知与公告", () => Frame.Navigate(typeof(NoticesPage))),
            ("\uE945", "空闲充电桩", "查询空闲充电桩", () => Frame.Navigate(typeof(ChargingPilePage))),
            ("\uE71D", "全部功能", "查看全部模块入口", () => Frame.Navigate(typeof(AppsPage))),
        };
        var rowCount = (items.Length + columns - 1) / columns;
        for (var row = 0; row < rowCount; row++)
            QuickAccessHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var card = SettingCard.Create(item.Glyph, item.Title, item.Description, null, item.Go);
            Grid.SetRow(card, index / columns);
            Grid.SetColumn(card, index % columns);
            if (index == items.Length - 1 && items.Length % columns == 1)
                Grid.SetColumnSpan(card, columns);
            QuickAccessHost.Children.Add(card);
        }
    }
    private void ScheduleButton_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(SchedulePage));
    }
}

