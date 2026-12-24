using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;
using Windows.System;

namespace MyChu_WinUI.Features.AcademicCalendar;

public sealed partial class CalendarPage : Page
{
    private readonly AcademicCalendarService _service = new();
    private List<CalendarTerm> _terms = [];
    private CalendarData? _current;
    private bool _updatingTerm;
    private bool _loading;
    private int _generation;

    public CalendarPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        await LoadCalendarAsync(null, resetTermPicker: true);
    }

    private async void TermPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingTerm || TermPicker.SelectedIndex < 1 ||
            TermPicker.SelectedIndex - 1 >= _terms.Count)
        {
            return;
        }
        var term = _terms[TermPicker.SelectedIndex - 1];
        if (_current?.Term.Id == term.Id) return;
        await LoadCalendarAsync(term, resetTermPicker: false);
    }

    private async Task LoadCalendarAsync(CalendarTerm? term, bool resetTermPicker)
    {
        if (_loading) return;
        var generation = ++_generation;
        _loading = true;
        StatusText.Text = "正在读取校历…";
        try
        {
            await CaptureSessionCookiesAsync();
            if (term is null)
            {
                _terms = await _service.FetchTermsAsync(CancellationToken.None);
                if (resetTermPicker)
                {
                    _updatingTerm = true;
                    try
                    {
                        var items = new List<string> { "当前学期" };
                        items.AddRange(_terms.Select(t => t.Label));
                        TermPicker.ItemsSource = items;
                        TermPicker.SelectedIndex = 0;
                    }
                    finally
                    {
                        _updatingTerm = false;
                    }
                }
            }
            var data = await _service.FetchCalendarAsync(term, CancellationToken.None);
            if (generation != _generation) return;
            _current = data;
            Render(data);
            // Surface which term the server actually returned; a mismatch means
            // the upstream ignored xn/xq for this selection.
            if (term is not null && data.Term.Id != term.Id)
            {
                StatusText.Text = $"请求了 {term.Label}，但服务端返回 {data.Term.Label}。";
            }
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            StatusText.Text = "读取失败：" + error.Message;
            if (_current is null)
            {
                ContentScroll.Visibility = Visibility.Collapsed;
                EmptyPanel.Visibility = Visibility.Visible;
                EmptyTitleText.Text = "校历读取失败";
                EmptyDetailText.Text = error.Message;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task CaptureSessionCookiesAsync()
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(SessionWebView);
        await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core);
        await WebViewSessionStore.CaptureAsync(core, WebViewSessionStore.CampusAuthOrigins);
    }

    private void Render(CalendarData data)
    {
        ContentScroll.Visibility = Visibility.Visible;
        EmptyPanel.Visibility = Visibility.Collapsed;

        TermTitleText.Text = data.Term.Label;
        var start = data.Term.StartDate;
        var totalTeaching = data.Weeks.Count(week => !week.IsHoliday);
        var summary = start is { } value
            ? $"{value:yyyy年M月d日} 开课 · 共 {data.Weeks.Count} 周（教学 {totalTeaching} 周）"
            : $"共 {data.Weeks.Count} 周（教学 {totalTeaching} 周）";
        if (!string.IsNullOrWhiteSpace(data.Term.Description))
        {
            summary += $" · {data.Term.Description}";
        }
        TermSummaryText.Text = summary;

        var today = DateTime.Now.Date;
        WeeksHost.Children.Clear();
        foreach (var week in data.Weeks)
        {
            WeeksHost.Children.Add(CreateWeekCard(week, today));
        }

        EventsHost.Children.Clear();
        if (data.Events.Count > 0)
        {
            EventsHost.Visibility = Visibility.Visible;
            foreach (var calendarEvent in data.Events)
            {
                EventsHost.Children.Add(CreateEventCard(calendarEvent, today));
            }
        }
        else
        {
            EventsHost.Visibility = Visibility.Collapsed;
        }

        StatusText.Text = data.Weeks.Count > 0
            ? (data.WeekFor(today) is { } current
                ? current.IsHoliday
                    ? "今天是假期"
                    : $"今天是第 {current.Week} 教学周"
                : "今天不在校历周期内")
            : "本学期没有校历数据";
    }

    private FrameworkElement CreateWeekCard(CalendarWeek week, DateTime today)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var isCurrent = week.Contains(today);
        grid.Children.Add(new TextBlock
        {
            Text = week.IsHoliday ? $"假 {week.Week}" : $"周 {week.Week}",
            FontWeight = isCurrent
                ? Microsoft.UI.Text.FontWeights.Bold
                : Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var dates = new TextBlock
        {
            Text = $"{week.StartDate:M月d日} – {week.EndDate:M月d日}",
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(dates, 1);
        grid.Children.Add(dates);
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (!string.IsNullOrWhiteSpace(week.Event))
        {
            right.Children.Add(new TextBlock
            {
                Text = week.Event,
                FontSize = 12,
                Opacity = 0.8,
            });
        }
        if (isCurrent)
        {
            right.Children.Add(CreateBadge("本周", "AccentFillColorDefaultBrush",
                "TextOnAccentFillColorPrimaryBrush"));
        }
        else if (week.IsHoliday)
        {
            right.Children.Add(CreateBadge("假期", "SystemFillColorAttentionBackgroundBrush",
                "SystemFillColorAttentionForegroundBrush"));
        }
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        return new Border
        {
            Background = ThemeBrush(isCurrent
                ? "CardBackgroundFillColorSecondaryBrush"
                : "CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 8, 14, 8),
            Child = grid,
        };
    }

    private FrameworkElement CreateEventCard(CalendarEvent calendarEvent, DateTime today)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = calendarEvent.Date.ToString("M月d日"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var title = new TextBlock
        {
            Text = calendarEvent.Title,
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        var tag = calendarEvent.IsCommonHoliday ? "法定假日" : "校级日程";
        var badge = CreateBadge(tag, "SystemFillColorNeutralBackgroundBrush",
            "TextFillColorSecondaryBrush");
        Grid.SetColumn(badge, 2);
        grid.Children.Add(badge);

        return new Border
        {
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 8, 14, 8),
            Child = grid,
        };
    }

    private FrameworkElement CreateBadge(
        string text,
        string backgroundResource,
        string foregroundResource)
    {
        return new Border
        {
            Background = ThemeBrush(backgroundResource),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = ThemeBrush(foregroundResource),
            },
        };
    }

    private Brush ThemeBrush(string resourceName)
    {
        if (Application.Current.Resources.TryGetValue(resourceName, out var value) &&
            value is Brush brush)
        {
            return brush;
        }
        return new SolidColorBrush(Colors.Transparent);
    }
}
