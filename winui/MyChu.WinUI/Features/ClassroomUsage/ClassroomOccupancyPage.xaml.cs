using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace MyChu_WinUI.Features.ClassroomUsage;

/// <summary>Single-room occupancy detail: port of classroom_usage_detail_page.dart.</summary>
public sealed partial class ClassroomOccupancyPage : Page
{
    private RoomUsageItem _room = new("", "", null, null, "", null, null, null);
    private RoomisSessionService? _session;
    private DateTime _today;
    private DateTime _selectedDate;
    private IReadOnlyList<RoomOccupancyEvent> _events = [];
    private string? _error;
    private bool _loading = true;
    private int _generation;
    private bool _awaitingInteractiveLogin;
    private bool _initialized;

    public ClassroomOccupancyPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not ClassroomOccupancyParameter parameter) return;
        HiddenWebView.NavigationCompleted += HiddenWebView_NavigationCompleted;
        var now = DateTime.Now;
        _today = new DateTime(now.Year, now.Month, now.Day);
        _room = parameter.Room;
        _session = parameter.Session;
        _selectedDate = parameter.InitialDate.Date;
        RoomTitle.Text = _room.Name;
        var location = string.Join(" ", new[] { _room.CampusName, _room.BuildingName }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        var summaryParts = new List<string>();
        if (location.Length > 0) summaryParts.Add(location);
        if (!string.IsNullOrEmpty(_room.Capacity) && _room.Capacity != "0")
            summaryParts.Add($"可容纳 {_room.Capacity} 人");
        RoomSummary.Text = string.Join(" · ", summaryParts);
        OtherDatePicker.MinDate = new DateTimeOffset(_today.AddDays(-30));
        OtherDatePicker.MaxDate = new DateTimeOffset(_today.AddDays(180));
        _initialized = true;
        BuildDateStrip();
        _ = LoadEventsAsync(clearExisting: true);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        HiddenWebView.NavigationCompleted -= HiddenWebView_NavigationCompleted;
        base.OnNavigatedFrom(e);
    }

    private static string WeekdayLabel(DayOfWeek weekday) => weekday switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };

    private string ChipDateLabel(DateTime date)
    {
        var diff = (int)(date.Date - _today).TotalDays;
        var prefix = diff == 0 ? "今天" : diff == 1 ? "明天" : WeekdayLabel(date.DayOfWeek);
        return $"{prefix} {date.Month}/{date.Day}";
    }

    private void BuildDateStrip()
    {
        DateStrip.Children.Clear();
        var quickDates = Enumerable.Range(0, 7).Select(offset => _today.AddDays(offset)).ToList();
        if (quickDates.All(date => date != _selectedDate))
            quickDates.Insert(0, _selectedDate);
        foreach (var date in quickDates)
        {
            var button = new Button
            {
                Content = ChipDateLabel(date),
                Tag = date,
            };
            if (date == _selectedDate)
                button.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x40, 0x60, 0xCD, 0xCA));
            button.Click += async (_, _) =>
            {
                if (_selectedDate == date) return;
                _selectedDate = date;
                BuildDateStrip();
                await LoadEventsAsync(clearExisting: true);
            };
            DateStrip.Children.Add(button);
        }
    }

    private async void OtherDatePicker_DateChanged(CalendarDatePicker sender,
        CalendarDatePickerDateChangedEventArgs args)
    {
        if (!_initialized || args.NewDate is not { } value) return;
        var picked = new DateTime(value.Year, value.Month, value.Day);
        if (picked == _selectedDate) return;
        _selectedDate = picked;
        BuildDateStrip();
        await LoadEventsAsync(clearExisting: true);
    }

    private async Task LoadEventsAsync(bool clearExisting)
    {
        if (_session is null) return;
        var generation = ++_generation;
        var dateText = _selectedDate.ToString("yyyy-MM-dd");
        if (clearExisting) _events = [];
        _loading = true;
        _error = null;
        Render();
        try
        {
            var uri = _session.SpaceEventsUri(_room.Id, dateText, dateText);
            var body = await _session.GetTextAsync(uri, HiddenWebView, "教室占用时段", CancellationToken.None);
            if (generation != _generation) return;
            var parsed = RoomisParser.ParseOccupancyEvents(body);
            _events = RoomisParser.MergeAdjacentRoomEvents(parsed);
            _loading = false;
            Render();
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            _loading = false;
            _error = DetailErrorMessage(error);
            if (error is RoomUsageAuthenticationException)
                LoginButton.Visibility = Visibility.Visible;
            Render();
        }
    }

    private static string DetailErrorMessage(Exception error) => error switch
    {
        RoomUsageAuthenticationException => "教室平台登录状态已失效，请重新登录后重试。",
        _ => "教室占用时段暂时无法加载，请稍后重试。",
    };

    private void Render()
    {
        EventsHost.Children.Clear();
        RetryButton.Visibility = Visibility.Collapsed;
        StateText.Visibility = Visibility.Collapsed;

        if (_loading && _events.Count == 0)
        {
            StateText.Text = "加载中…";
            StateText.Visibility = Visibility.Visible;
            return;
        }
        if (_error is not null && _events.Count == 0)
        {
            StateText.Text = _error;
            StateText.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Visible;
            return;
        }
        if (_events.Count == 0)
        {
            StateText.Text = "当日全天无占用";
            StateText.Visibility = Visibility.Visible;
            return;
        }
        foreach (var item in _events)
            EventsHost.Children.Add(CreateEventCard(item));
    }

    private FrameworkElement CreateEventCard(RoomOccupancyEvent item)
    {
        var (typeLabel, badgeBg, badgeFg) = item.Type switch
        {
            RoomOccupancyEventType.Timetable => ("课程",
                Windows.UI.Color.FromArgb(0x33, 0x60, 0xCD, 0xCA), Windows.UI.Color.FromArgb(0xFF, 0x8C, 0xE0, 0xDA)),
            RoomOccupancyEventType.Booking => ("预约",
                Windows.UI.Color.FromArgb(0x33, 0xFF, 0x98, 0x00), Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xB7, 0x4D)),
            RoomOccupancyEventType.Exam => ("考试",
                Windows.UI.Color.FromArgb(0x33, 0xF4, 0x43, 0x36), Windows.UI.Color.FromArgb(0xFF, 0xFF, 0x8A, 0x80)),
            _ => ("占用",
                Windows.UI.Color.FromArgb(0x33, 0x88, 0x88, 0x88), Windows.UI.Color.FromArgb(0xFF, 0xBB, 0xBB, 0xBB)),
        };

        var panel = new StackPanel { Spacing = 4 };
        var top = new Grid { ColumnSpacing = 8 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var timePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        timePanel.Children.Add(new TextBlock
        {
            Text = item.TimeRangeLabel,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        if (item.SlotLabel is not null)
        {
            timePanel.Children.Add(new TextBlock
            {
                Text = item.SlotLabel,
                FontSize = 12,
                Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        top.Children.Add(timePanel);
        var badge = new Border
        {
            Padding = new Thickness(8, 3, 8, 3),
            CornerRadius = new CornerRadius(99),
            Background = new SolidColorBrush(badgeBg),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = typeLabel,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(badgeFg),
            },
        };
        Grid.SetColumn(badge, 1);
        top.Children.Add(badge);
        panel.Children.Add(top);

        panel.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        var who = item.Teachers.Count > 0 ? string.Join("、", item.Teachers) : item.OrganizerName ?? "";
        var meta = new List<string>();
        if (!string.IsNullOrEmpty(who)) meta.Add(who);
        if (!string.IsNullOrEmpty(item.DepartmentName)) meta.Add(item.DepartmentName);
        if (meta.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", meta),
                FontSize = 12,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        return new Border
        {
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            Child = panel,
        };
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadEventsAsync(clearExisting: false);
    }

    private void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadEventsAsync(clearExisting: false);
    }

    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        _awaitingInteractiveLogin = true;
        HiddenWebView.Width = double.NaN;
        HiddenWebView.Height = double.NaN;
        HiddenWebView.HorizontalAlignment = HorizontalAlignment.Stretch;
        HiddenWebView.VerticalAlignment = VerticalAlignment.Stretch;
        HiddenWebView.Opacity = 1;
        HiddenWebView.IsHitTestVisible = true;
        Grid.SetRowSpan(HiddenWebView, 4);
        var core = await Services.CampusWebViewBootstrap.EnsureAsync(HiddenWebView);
        var state = Convert.ToHexStringLower(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(18));
        core.Navigate("https://identity.chd.edu.cn/auth/realms/chd/protocol/openid-connect/auth" +
                      "?client_id=roomis-h5&redirect_uri=" +
                      Uri.EscapeDataString("https://roomis-mobile.chd.edu.cn/login/identity") +
                      "&response_type=code&scope=openid&state=" + state);
        RoomSummary.Text = "请在页面中完成 roomis 登录，完成后自动继续。";
    }

    private async void HiddenWebView_NavigationCompleted(WebView2 sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!_awaitingInteractiveLogin || !args.IsSuccess) return;
        Uri? callbackUri = sender.Source;
        if (callbackUri is not null &&
            callbackUri.Host == "roomis-mobile.chd.edu.cn" &&
            callbackUri.AbsolutePath == "/login/identity")
        {
            _awaitingInteractiveLogin = false;
            HiddenWebView.Width = 1;
            HiddenWebView.Height = 1;
            HiddenWebView.Opacity = 0;
            HiddenWebView.IsHitTestVisible = false;
            Grid.SetRowSpan(HiddenWebView, 1);
            await LoadEventsAsync(clearExisting: true);
        }
    }
}
