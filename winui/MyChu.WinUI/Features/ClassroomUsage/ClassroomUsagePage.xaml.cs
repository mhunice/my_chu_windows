using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;
using Windows.System;
using Windows.UI;

namespace MyChu_WinUI.Features.ClassroomUsage;

/// <summary>Faithful port of the Flutter classroom_usage_page + service + models.</summary>
public sealed partial class ClassroomUsagePage : Page
{
    private const int PageSize = 20;
    private static readonly (int Start, int End)[] PeriodShortcuts =
        [(1, 2), (3, 4), (5, 6), (7, 8), (9, 11)];
    private static readonly string[] HalfHourSlots = BuildHalfHourSlots();

    private readonly RoomisSessionService _session = new();
    private List<RoomLocationNode> _locations = [];
    private string? _locationsError;
    private bool _locationsLoading;
    private string _selectedLocationId = "0";

    private DateTime _date;
    private string _beginTime = "00:00";
    private string _endTime = "02:00";
    private TimeSpanOption? _timeSpan = TimeSpanOption.TwoHours;
    private RoomUsageStatus? _statusFilter = RoomUsageStatus.Free;

    private List<RoomUsageItem> _items = [];
    private string? _itemsError;
    private string? _loadMoreError;
    private bool _itemsLoading;
    private bool _loadingMore;
    private bool _hasMore;
    private int _pageIndex;
    private SpacesQuery? _submittedQuery;
    private int _spacesGeneration;
    private int _locationsGeneration;

    private bool _awaitingInteractiveLogin;
    private bool _initialized;

    private sealed record SpacesQuery(
        string Date,
        string BeginTime,
        string EndTime,
        string BuildingId,
        RoomUsageStatus? StatusFilter,
        string Keyword);

    public ClassroomUsagePage()
    {
        InitializeComponent();
        ApplyDefaultSchedule();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        HiddenWebView.NavigationCompleted += HiddenWebView_NavigationCompleted;
        UpdateFilterLabels();
        if (!_initialized)
        {
            _initialized = true;
            _ = InitializeAsync();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        HiddenWebView.NavigationCompleted -= HiddenWebView_NavigationCompleted;
        base.OnNavigatedFrom(e);
    }

    // ---------- defaults & formatting ----------

    private void ApplyDefaultSchedule()
    {
        var now = DateTime.Now;
        _date = new DateTime(now.Year, now.Month, now.Day);
        var totalMinutes = now.Hour * 60 + now.Minute;
        var rounded = ((totalMinutes + 29) / 30) * 30;
        var startMinutes = Math.Clamp(rounded, 0, 23 * 60);
        _beginTime = TimeFormatting.FromMinutes(startMinutes);
        _timeSpan = TimeSpanOption.TwoHours;
        _endTime = EndForSpan(_beginTime, _timeSpan);
    }

    private static string EndForSpan(string beginTime, TimeSpanOption? span)
    {
        if (span?.Hours is not { } hours) return "23:59";
        var parts = beginTime.Split(':');
        var startMinutes = int.Parse(parts[0], CultureInfo.InvariantCulture) * 60 +
                           int.Parse(parts[1], CultureInfo.InvariantCulture);
        var endMinutes = startMinutes + hours * 60;
        if (endMinutes >= 24 * 60) return "23:59";
        return TimeFormatting.FromMinutes(endMinutes);
    }

    private static string[] BuildHalfHourSlots()
    {
        var slots = new List<string>();
        for (var hour = 0; hour < 24; hour++)
        {
            slots.Add($"{hour:00}:00");
            slots.Add($"{hour:00}:30");
        }
        return slots.ToArray();
    }

    private static string IsoDate(DateTime date) => date.ToString("yyyy-MM-dd");

    private static bool IsSameDay(DateTime a, DateTime b) =>
        a.Year == b.Year && a.Month == b.Month && a.Day == b.Day;

    private static string SheetDateLabel(DateTime date, DateTime today)
    {
        var diff = (int)(date.Date - today.Date).TotalDays;
        if (diff == 0) return "今天";
        if (diff == 1) return "明天";
        var weekday = date.DayOfWeek switch
        {
            DayOfWeek.Monday => "周一",
            DayOfWeek.Tuesday => "周二",
            DayOfWeek.Wednesday => "周三",
            DayOfWeek.Thursday => "周四",
            DayOfWeek.Friday => "周五",
            DayOfWeek.Saturday => "周六",
            _ => "周日",
        };
        return $"{date.Month}-{date.Day} {weekday}";
    }

    private string LocationDisplayLabel()
    {
        if (_selectedLocationId == "0") return "全部";
        foreach (var campus in _locations)
        {
            var hit = campus.FindById(_selectedLocationId);
            if (hit is not null) return hit.Name;
        }
        return "位置";
    }

    private string StatusDisplayLabel() => _statusFilter switch
    {
        RoomUsageStatus.Free => "空闲",
        RoomUsageStatus.Occupied => "占用",
        _ => "全部",
    };

    private void UpdateFilterLabels()
    {
        LocationButton.Content = LocationDisplayLabel();
        StatusButton.Content = StatusDisplayLabel();
        var now = DateTime.Now;
        var today = new DateTime(now.Year, now.Month, now.Day);
        var dateLabel = IsSameDay(_date, today) ? "今天"
            : IsSameDay(_date, today.AddDays(1)) ? "明天"
            : $"{_date.Month}月{_date.Day}日";
        TimeButton.Content = $"{dateLabel} {_beginTime}–{_endTime}";
    }

    // ---------- init & locations ----------

    private async Task InitializeAsync()
    {
        _selectedLocationId = await ReadPreferredLocationAsync() ?? "0";
        await LoadLocationsAsync();
        if (!IsLoaded && XamlRoot is null) return;
        await LoadFirstPageAsync(clearExisting: true);
    }

    private static string PreferredLocationPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "classroom_usage_location.txt");

    private static async Task<string?> ReadPreferredLocationAsync()
    {
        try
        {
            if (!File.Exists(PreferredLocationPath)) return null;
            var text = (await File.ReadAllTextAsync(PreferredLocationPath)).Trim();
            return text.Length == 0 ? null : text;
        }
        catch { return null; }
    }

    private static async Task SavePreferredLocationAsync(string id)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferredLocationPath)!);
            await File.WriteAllTextAsync(PreferredLocationPath, id);
        }
        catch { }
    }

    private async Task LoadLocationsAsync(bool force = false)
    {
        if (_locationsLoading) return;
        var generation = ++_locationsGeneration;
        _locationsLoading = true;
        try
        {
            var body = await _session.GetTextAsync(_session.LocationsUri, HiddenWebView,
                "校区楼栋列表", CancellationToken.None);
            if (generation != _locationsGeneration) return;
            _locations = RoomisParser.ParseLocations(body).ToList();
            _locationsError = null;
            _selectedLocationId = ResolveDefaultLocationId(_locations, _selectedLocationId);
        }
        catch (RoomUsageAuthenticationException)
        {
            if (generation == _locationsGeneration)
            {
                _locationsError = "教室平台登录状态已失效，请重新登录后重试。";
                LoginButton.Visibility = Visibility.Visible;
            }
        }
        catch (Exception error)
        {
            if (generation == _locationsGeneration)
                _locationsError = error.Message;
        }
        finally
        {
            if (generation == _locationsGeneration) _locationsLoading = false;
        }
    }

    private static string ResolveDefaultLocationId(List<RoomLocationNode> campuses, string? storedLocationId)
    {
        if (storedLocationId == "0") return "0";
        if (!string.IsNullOrEmpty(storedLocationId) &&
            campuses.Any(campus => campus.FindById(storedLocationId) is not null))
        {
            return storedLocationId;
        }
        // Default campus preference is weishui ("北校区").
        foreach (var campus in campuses)
        {
            if (campus.Name.Contains("北校区", StringComparison.Ordinal))
                return campus.Id;
        }
        return "0";
    }

    // ---------- search ----------

    private SpacesQuery CurrentQuery() => new(
        IsoDate(_date),
        _beginTime,
        _endTime,
        _selectedLocationId,
        _statusFilter,
        SearchBox.Text.Trim());

    private async Task LoadFirstPageAsync(bool clearExisting)
    {
        var generation = ++_spacesGeneration;
        var query = CurrentQuery();
        var isNewQuery = _submittedQuery != query || clearExisting;
        if (isNewQuery)
        {
            _items = [];
            _pageIndex = 0;
            _hasMore = false;
        }
        _submittedQuery = query;
        _itemsLoading = true;
        _loadingMore = false;
        _itemsError = null;
        _loadMoreError = null;
        Render();
        try
        {
            var page = await FetchNextNonemptyPageAsync(query, 1, generation);
            if (page is null || generation != _spacesGeneration) return;
            _items = page.Items.ToList();
            _pageIndex = page.PageIndex;
            _hasMore = page.HasMore;
            _itemsLoading = false;
            Render();
        }
        catch (Exception error)
        {
            if (generation != _spacesGeneration) return;
            _itemsLoading = false;
            _itemsError = ErrorMessage(error);
            Render();
        }
    }

    private async Task LoadMoreAsync()
    {
        if (_itemsLoading || _loadingMore || !_hasMore) return;
        var query = _submittedQuery;
        if (query is null) return;
        var generation = _spacesGeneration;
        var nextPage = _pageIndex + 1;
        _loadingMore = true;
        _loadMoreError = null;
        Render();
        try
        {
            var page = await FetchNextNonemptyPageAsync(query, nextPage, generation);
            if (page is null || generation != _spacesGeneration) return;
            var seenIds = _items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var item in page.Items)
                if (seenIds.Add(item.Id)) _items.Add(item);
            _pageIndex = page.PageIndex;
            _hasMore = page.HasMore;
            _loadingMore = false;
            Render();
        }
        catch (Exception error)
        {
            if (generation != _spacesGeneration) return;
            _loadingMore = false;
            _loadMoreError = ErrorMessage(error);
            Render();
        }
    }

    private async Task<RoomUsageSearchPage?> FetchNextNonemptyPageAsync(
        SpacesQuery query, int pageIndex, int generation)
    {
        while (generation == _spacesGeneration)
        {
            var page = await FetchPageAsync(query, pageIndex);
            if (page.HasMore && page.PageIndex < pageIndex)
                throw new FormatException("教室查询分页未推进");
            if (page.Items.Count > 0 || !page.HasMore) return page;
            pageIndex = page.PageIndex + 1;
        }
        return null;
    }

    private async Task<RoomUsageSearchPage> FetchPageAsync(SpacesQuery query, int pageIndex)
    {
        var uri = _session.SearchSpacesUri(query.Date, query.BeginTime, query.EndTime,
            query.BuildingId, query.StatusFilter, query.Keyword, PageSize, pageIndex);
        var body = await _session.GetTextAsync(uri, HiddenWebView, "教室查询", CancellationToken.None);
        var page = RoomisParser.ParseSearchPage(body);
        if (query.Keyword.Length == 0 && query.StatusFilter == RoomUsageStatus.Free)
        {
            var filtered = page.Items.Where(item => item.DisplayStatus == RoomUsageStatus.Free).ToList();
            return new RoomUsageSearchPage(filtered, page.TotalCount, page.PageIndex, page.PageSize);
        }
        return page;
    }

    private static string ErrorMessage(Exception error) => error switch
    {
        RoomUsageAuthenticationException => "教室平台登录状态已失效，请重新登录后重试。",
        _ => "教室信息暂时无法加载，请稍后重试。",
    };

    // ---------- rendering ----------

    private void Render()
    {
        RoomsHost.Children.Clear();
        LoadMoreButton.Visibility = Visibility.Collapsed;
        LoadMoreErrorText.Visibility = Visibility.Collapsed;
        RetryButton.Visibility = Visibility.Collapsed;
        ListStateText.Visibility = Visibility.Collapsed;

        if ((_itemsLoading || _submittedQuery is null) && _items.Count == 0)
        {
            StatusText.Text = "正在查询教室…";
            ListStateText.Text = "加载中…";
            ListStateText.Visibility = Visibility.Visible;
            return;
        }

        if (_itemsError is not null && _items.Count == 0)
        {
            StatusText.Text = "";
            ListStateText.Text = _itemsError;
            ListStateText.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Visible;
            return;
        }

        if (_items.Count == 0)
        {
            StatusText.Text = "";
            var empty = _submittedQuery?.Keyword.Length > 0
                ? "未找到匹配的教室"
                : _statusFilter == RoomUsageStatus.Free
                    ? "该区域此时段暂无空教室"
                    : "该区域暂无教室数据";
            ListStateText.Text = empty;
            ListStateText.Visibility = Visibility.Visible;
            return;
        }

        StatusText.Text = $"共 {_items.Count} 间" + (_hasMore ? "，可继续加载" : "");

        var showStatus = _submittedQuery?.Keyword.Length == 0;
        foreach (var item in _items)
        {
            RoomsHost.Children.Add(CreateRoomCard(item, showStatus));
        }

        LoadMoreButton.Visibility = _hasMore ? Visibility.Visible : Visibility.Collapsed;
        if (_loadMoreError is not null)
        {
            LoadMoreErrorText.Text = _loadMoreError;
            LoadMoreErrorText.Visibility = Visibility.Visible;
        }
    }

    private FrameworkElement CreateRoomCard(RoomUsageItem item, bool showStatus)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconBox = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0x60, 0xCD, 0xCA)),
            Child = new FontIcon { Glyph = "\uE7F7", FontSize = 20 },
        };
        grid.Children.Add(iconBox);

        var textPanel = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        textPanel.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrEmpty(item.Capacity) && item.Capacity != "0")
        {
            textPanel.Children.Add(new TextBlock
            {
                Text = $"可容纳 {item.Capacity} 人",
                FontSize = 12,
                Opacity = 0.7,
            });
        }
        Grid.SetColumn(textPanel, 1);
        grid.Children.Add(textPanel);

        if (showStatus)
        {
            var chip = CreateStatusChip(item.DisplayStatus);
            Grid.SetColumn(chip, 2);
            grid.Children.Add(chip);
        }

        var chevron = new FontIcon { Glyph = "\uE76C", FontSize = 12, Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(chevron, 3);
        grid.Children.Add(chevron);

        var card = new Button
        {
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = grid,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, item.Name);
        card.Click += (_, _) => OpenRoomDetail(item);
        return card;
    }

    private static Border CreateStatusChip(RoomUsageStatus status)
    {
        var (label, background, foreground) = status switch
        {
            RoomUsageStatus.Free => ("空闲", Color.FromArgb(0x33, 0x4C, 0xAF, 0x50), Color.FromArgb(0xFF, 0x9C, 0xE0, 0x9C)),
            RoomUsageStatus.Occupied => ("占用", Color.FromArgb(0x33, 0xFF, 0x98, 0x00), Color.FromArgb(0xFF, 0xFF, 0xB7, 0x4D)),
            _ => ("未知", Color.FromArgb(0x33, 0x88, 0x88, 0x88), Color.FromArgb(0xFF, 0xBB, 0xBB, 0xBB)),
        };
        return new Border
        {
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(99),
            Background = new SolidColorBrush(background),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = label,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(foreground),
            },
        };
    }

    private void OpenRoomDetail(RoomUsageItem item)
    {
        Frame.Navigate(typeof(ClassroomOccupancyPage),
            new ClassroomOccupancyParameter(item, _date, _session));
    }

    // ---------- event handlers ----------

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadLocationsAsync(force: true);
        await LoadFirstPageAsync(clearExisting: false);
    }

    private void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadFirstPageAsync(clearExisting: false);
    }

    private void LoadMoreButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadMoreAsync();
    }

    private void ListScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        if (ListScroll.ScrollableHeight <= 0) return;
        if (ListScroll.VerticalOffset >= ListScroll.ScrollableHeight - 240 &&
            _hasMore && !_itemsLoading && !_loadingMore && _loadMoreError is null)
        {
            _ = LoadMoreAsync();
        }
    }

    private async void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "数据说明",
            Content = "数据由学校教室预约平台提供，请以实际为准。",
            CloseButtonText = "知道了",
        };
        await dialog.ShowAsync();
    }

    private void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadFirstPageAsync(clearExisting: true);
    }

    private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) _ = LoadFirstPageAsync(clearExisting: true);
    }

    private async void LocationButton_Click(object sender, RoutedEventArgs e)
    {
        if (_locations.Count == 0 && !_locationsLoading)
        {
            await LoadLocationsAsync(force: true);
        }
        var picked = await ShowLocationDialogAsync();
        if (picked is null) return;
        SearchBox.Text = string.Empty;
        _selectedLocationId = picked;
        UpdateFilterLabels();
        await SavePreferredLocationAsync(picked);
        await LoadFirstPageAsync(clearExisting: true);
    }

    private async Task<string?> ShowLocationDialogAsync()
    {
        var picked = new TaskCompletionSource<string?>();
        var list = new StackPanel { Spacing = 4 };
        ContentDialog? dialog = null;

        void AddOption(string label, string id)
        {
            var button = new Button
            {
                Content = label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            button.Click += (_, _) => { picked.TrySetResult(id); dialog?.Hide(); };
            list.Children.Add(button);
        }

        AddOption("全部校区", "0");
        if (_locations.Count > 0)
        {
            // Campus chips, matching the original sheet.
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var activeCampusId = _locations
                .FirstOrDefault(campus => campus.FindById(_selectedLocationId) is not null)?.Id
                ?? _locations[0].Id;
            var activeCampus = _locations.FirstOrDefault(campus => campus.Id == activeCampusId) ?? _locations[0];

            void RebuildBuildings(StackPanel host, RoomLocationNode campus)
            {
                host.Children.Clear();
                var all = new Button
                {
                    Content = $"全部（{campus.Name}）",
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                };
                all.Click += (_, _) => { picked.TrySetResult(campus.Id); dialog?.Hide(); };
                host.Children.Add(all);
                foreach (var building in campus.Children)
                {
                    var button = new Button
                    {
                        Content = building.Name,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                    };
                    button.Click += (_, _) => { picked.TrySetResult(building.Id); dialog?.Hide(); };
                    host.Children.Add(button);
                }
            }

            var buildingsHost = new StackPanel { Spacing = 4 };
            foreach (var campus in _locations)
            {
                var chip = new Button
                {
                    Content = campus.Name,
                    Tag = campus,
                };
                if (campus.Id == activeCampus.Id)
                {
                    chip.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x40, 0x60, 0xCD, 0xCA));
                }
                chip.Click += (_, _) =>
                {
                    activeCampus = campus;
                    RebuildBuildings(buildingsHost, campus);
                    foreach (var child in chips.Children.OfType<Button>())
                        child.Background = child.Tag is RoomLocationNode node && node.Id == campus.Id
                            ? new SolidColorBrush(Windows.UI.Color.FromArgb(0x40, 0x60, 0xCD, 0xCA))
                            : null;
                };
                chips.Children.Add(chip);
            }
            list.Children.Add(chips);
            list.Children.Add(buildingsHost);
            RebuildBuildings(buildingsHost, activeCampus);
        }

        dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "选择位置",
            Content = new ScrollViewer { Content = list, MaxHeight = 420 },
            CloseButtonText = "取消",
        };
        await dialog.ShowAsync();
        return picked.Task.IsCompletedSuccessfully ? picked.Task.Result : null;
    }

    private async void TimeButton_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        var today = new DateTime(now.Year, now.Month, now.Day);
        var scheduleMode = TeachingSchedules.ModeForLocation(_locations, _selectedLocationId,
            TeachingScheduleMode.Weishui);
        var schedule = TeachingSchedules.For(scheduleMode);

        var tempDate = _date;
        var tempBegin = _beginTime;
        var tempEnd = _endTime;
        var tempSpan = _timeSpan;

        var summary = new TextBlock { Opacity = 0.75, FontSize = 12 };
        void UpdateSummary()
        {
            var todayNow = DateTime.Now.Date;
            var label = IsSameDay(tempDate, todayNow) ? "今天"
                : IsSameDay(tempDate, todayNow.AddDays(1)) ? "明天"
                : $"{tempDate.Month}月{tempDate.Day}日";
            summary.Text = $"{label} {tempBegin}–{tempEnd}";
        }

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "节次快捷", FontWeight = FontWeights.SemiBold, FontSize = 12 });
        var shortcuts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (start, end) in PeriodShortcuts)
        {
            var range = schedule.Range(start, end);
            if (range is null) continue;
            var button = new Button { Content = $"{start}–{end}节" };
            button.Click += (_, _) =>
            {
                tempBegin = range.StartText;
                tempEnd = range.EndText;
                tempSpan = null;
                UpdateSummary();
            };
            shortcuts.Children.Add(button);
        }
        panel.Children.Add(shortcuts);

        var dateCombo = new ComboBox { MinWidth = 200 };
        var dateLabels = new List<string>();
        var dateValues = new List<DateTime>();
        for (var i = 0; i < 14; i++)
        {
            var day = today.AddDays(i);
            dateLabels.Add(SheetDateLabel(day, today));
            dateValues.Add(day);
        }
        dateCombo.ItemsSource = dateLabels;
        dateCombo.SelectedIndex = Math.Max(0, dateValues.FindIndex(d => IsSameDay(d, tempDate)));
        panel.Children.Add(new TextBlock { Text = "日期（最近 14 天）", FontSize = 12 });
        panel.Children.Add(dateCombo);

        var datePicker = new CalendarDatePicker
        {
            Date = new DateTimeOffset(tempDate),
            MinDate = new DateTimeOffset(today.AddDays(-30)),
            MaxDate = new DateTimeOffset(today.AddDays(180)),
            PlaceholderText = "更多日期…",
        };
        datePicker.DateChanged += (_, args) =>
        {
            if (args.NewDate is { } value) tempDate = value.Date;
            UpdateSummary();
        };
        panel.Children.Add(datePicker);

        var slotCombo = new ComboBox { MinWidth = 200 };
        slotCombo.ItemsSource = HalfHourSlots;
        slotCombo.SelectedIndex = Math.Max(0, Array.IndexOf(HalfHourSlots, tempBegin));
        panel.Children.Add(new TextBlock { Text = "开始时间", FontSize = 12 });
        panel.Children.Add(slotCombo);

        var spanLabels = TimeSpanOption.All.Select(option => option.Label).ToList();
        var spanCombo = new ComboBox { MinWidth = 200 };
        spanCombo.ItemsSource = spanLabels;
        var spanIndex = tempSpan is null ? 0 : TimeSpanOption.All.ToList().IndexOf(tempSpan);
        spanCombo.SelectedIndex = Math.Max(0, spanIndex);
        panel.Children.Add(new TextBlock { Text = "时长", FontSize = 12 });
        panel.Children.Add(spanCombo);

        panel.Children.Add(summary);

        dateCombo.SelectionChanged += (_, _) =>
        {
            if (dateCombo.SelectedIndex >= 0 && dateCombo.SelectedIndex < dateValues.Count)
            {
                tempDate = dateValues[dateCombo.SelectedIndex];
                UpdateSummary();
            }
        };
        slotCombo.SelectionChanged += (_, _) =>
        {
            if (slotCombo.SelectedIndex >= 0 && slotCombo.SelectedIndex < HalfHourSlots.Length)
            {
                tempBegin = HalfHourSlots[slotCombo.SelectedIndex];
                tempSpan ??= TimeSpanOption.TwoHours;
                tempEnd = EndForSpan(tempBegin, tempSpan);
                UpdateSummary();
            }
        };
        spanCombo.SelectionChanged += (_, _) =>
        {
            if (spanCombo.SelectedIndex >= 0 && spanCombo.SelectedIndex < TimeSpanOption.All.Count)
            {
                tempSpan = TimeSpanOption.All[spanCombo.SelectedIndex];
                tempEnd = EndForSpan(tempBegin, tempSpan);
                UpdateSummary();
            }
        };

        UpdateSummary();

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "选择日期和时段",
            Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
            PrimaryButtonText = "确认",
            SecondaryButtonText = "重置",
            CloseButtonText = "取消",
        };
        dialog.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            var currentNow = DateTime.Now;
            tempDate = new DateTime(currentNow.Year, currentNow.Month, currentNow.Day);
            var mins = currentNow.Hour * 60 + currentNow.Minute;
            var startMins = Math.Clamp(((mins + 29) / 30) * 30, 0, 23 * 60);
            tempBegin = TimeFormatting.FromMinutes(startMins);
            tempSpan = TimeSpanOption.TwoHours;
            tempEnd = EndForSpan(tempBegin, tempSpan);
            dateCombo.SelectedIndex = 0;
            slotCombo.SelectedIndex = Math.Max(0, Array.IndexOf(HalfHourSlots, tempBegin));
            spanCombo.SelectedIndex = 1;
            UpdateSummary();
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        SearchBox.Text = string.Empty;
        _date = tempDate.Date;
        _beginTime = tempBegin;
        _endTime = tempEnd;
        _timeSpan = tempSpan;
        UpdateFilterLabels();
        await LoadFirstPageAsync(clearExisting: true);
    }

    private async void StatusButton_Click(object sender, RoutedEventArgs e)
    {
        var picked = new TaskCompletionSource<RoomUsageStatus?>();
        var panel = new StackPanel { Spacing = 4 };
        ContentDialog? dialog = null;
        foreach (var (label, value) in new (string, RoomUsageStatus?)[]
        {
            ("空闲", RoomUsageStatus.Free),
            ("全部", null),
            ("占用", RoomUsageStatus.Occupied),
        })
        {
            var button = new Button
            {
                Content = label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            var captured = value;
            button.Click += (_, _) => { picked.TrySetResult(captured); dialog?.Hide(); };
            panel.Children.Add(button);
        }
        dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "教室状态",
            Content = panel,
            CloseButtonText = "取消",
        };
        await dialog.ShowAsync();
        if (!picked.Task.IsCompletedSuccessfully) return;
        SearchBox.Text = string.Empty;
        _statusFilter = picked.Task.Result;
        UpdateFilterLabels();
        await LoadFirstPageAsync(clearExisting: true);
    }

    // ---------- interactive roomis login fallback ----------

    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        _awaitingInteractiveLogin = true;
        HiddenWebView.Width = double.NaN;
        HiddenWebView.Height = double.NaN;
        HiddenWebView.HorizontalAlignment = HorizontalAlignment.Stretch;
        HiddenWebView.VerticalAlignment = VerticalAlignment.Stretch;
        HiddenWebView.Opacity = 1;
        HiddenWebView.IsHitTestVisible = true;
        Grid.SetRowSpan(HiddenWebView, 3);
        var core = await CampusWebViewBootstrap.EnsureAsync(HiddenWebView);
        var state = Convert.ToHexStringLower(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(18));
        core.Navigate("https://identity.chd.edu.cn/auth/realms/chd/protocol/openid-connect/auth" +
                      "?client_id=roomis-h5&redirect_uri=" +
                      Uri.EscapeDataString("https://roomis-mobile.chd.edu.cn/login/identity") +
                      "&response_type=code&scope=openid&state=" + state);
        StatusText.Text = "请在页面中完成 roomis 登录，完成后自动继续。";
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
            StatusText.Text = "登录成功，正在重新加载…";
            await LoadLocationsAsync(force: true);
            await LoadFirstPageAsync(clearExisting: true);
        }
    }
}

public sealed record ClassroomOccupancyParameter(
    RoomUsageItem Room, DateTime InitialDate, RoomisSessionService Session);
