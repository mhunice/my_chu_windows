using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Features.AcademicCalendar;
using MyChu_WinUI.Features.AcademicSchedule;
using MyChu_WinUI.Features.CourseRecord;
using MyChu_WinUI.Services;
using Windows.UI;

namespace MyChu_WinUI.Pages;

public sealed partial class SchedulePage : Page
{
    private const double PeriodHeight = 68;
    private const double PeriodLabelWidth = 56;
    private static readonly string[] DayLabels =
        ["周一", "周二", "周三", "周四", "周五", "周六", "周日"];
    private static readonly string[] PeriodTimes =
    [
        "08:30–09:15", "09:20–10:05", "10:25–11:10", "11:15–12:00",
        "14:00–14:45", "14:50–15:35", "15:55–16:40", "16:45–17:30",
        "19:00–19:45", "19:50–20:35", "20:40–21:25",
    ];
    private static readonly uint[] LightBackgrounds =
    [
        0xFFD4ECFA, 0xFFCFEEE9, 0xFFDCEBDD, 0xFFDCE3FA, 0xFFCCEAF0,
        0xFFDAEFEA, 0xFFD9E9F7, 0xFFD9E3EF, 0xFFCCE4DF, 0xFFE1EDDF,
        0xFFCFE3F3, 0xFFD1E9ED, 0xFFDFE8F5, 0xFFCCE8E3, 0xFFE2EFE9,
    ];
    private static readonly uint[] LightForegrounds =
    [
        0xFF183B51, 0xFF163E37, 0xFF2A4030, 0xFF293858, 0xFF18404A,
        0xFF26453C, 0xFF263D53, 0xFF303B4D, 0xFF204238, 0xFF35432F,
        0xFF1E3A50, 0xFF1D4247, 0xFF303D56, 0xFF21463F, 0xFF34483D,
    ];
    private static readonly uint[] DarkBackgrounds =
    [
        0xFF26394F, 0xFF233E37, 0xFF443628, 0xFF383047, 0xFF343D29,
        0xFF2F354C, 0xFF442F3D, 0xFF233D43, 0xFF46302C, 0xFF403B26,
        0xFF2B3A46, 0xFF3E2E44, 0xFF2D3C3C, 0xFF3E352C, 0xFF36323F,
    ];

    private static int _lastSelectedWeek = 1;

    private readonly ShuweiScheduleImporter _importer = new();
    private readonly PersonalScheduleStore _personalStore = new();
    private AcademicSchedule? _schedule;
    private CancellationTokenSource? _importCts;
    private bool _importing;
    private bool _updatingWeek;
    private int _selectedWeek = 1;
    private int _maxWeek = 1;
    private int? _currentWeek;
    private bool _showNonCurrent = true;
    private bool _hideWeekend;
    private bool _exporting;
    private readonly AcademicCalendarService _calendarService = new();
    private static readonly Dictionary<string, string> ConflictSelections = new(StringComparer.Ordinal);
    private bool _isHoliday;
    private bool _loadingCalendar;
    private List<AcademicSemesterOption> _semesters = [];
    private bool _sourceClass;

    public SchedulePage()
    {
        InitializeComponent();
        ApplySourceUi();
    }

    private void SourcePersonal_Click(object sender, RoutedEventArgs e) => _ = SwitchSourceAsync(false);

    private void SourceFriend_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(FriendSchedulePage));

    private void SourceClass_Click(object sender, RoutedEventArgs e) => _ = SwitchSourceAsync(true);

    private void ApplySourceUi()
    {
        SourceButton.Content = _sourceClass ? "班级" : "个人";
        AddCourseButton.IsEnabled = !_sourceClass;
        RestoreOriginalButton.IsEnabled = !_sourceClass;
    }

    private async Task SwitchSourceAsync(bool administrativeClass)
    {
        if (_schedule is null || _sourceClass == administrativeClass || _importing) return;
        var semesterId = _schedule.SemesterId;
        _sourceClass = administrativeClass;
        ApplySourceUi();
        var cached = await ScheduleStore.LoadAsync(semesterId, administrativeClass);
        if (cached is not null)
        {
            if (!administrativeClass)
            {
                var (entries, deleted) = await _personalStore.LoadAsync(semesterId);
                cached = cached.WithPersonal(entries, deleted);
            }
            _schedule = cached;
            _currentWeek = AcademicTermCalendar.CurrentWeek(cached);
            _selectedWeek = _currentWeek ?? FirstWeekWithCourses(cached);
            _lastSelectedWeek = _selectedWeek;
            ConflictSelections.Clear();
            RenderAll();
            _ = LoadCalendarAsync();
            return;
        }
        await ImportSemesterAsync(
            semesterId,
            "正在获取班级课表（如未登录请在窗口内完成统一身份认证）…",
            administrativeClass);
    }

    private void HeaderGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 720;
        HeaderTitleColumn.Width = new GridLength(1, GridUnitType.Star);
        if (compact)
        {
            HeaderActionColumn.Width = new GridLength(0);
            Grid.SetRow(TitlePanel, 0);
            Grid.SetColumn(TitlePanel, 0);
            Grid.SetColumnSpan(TitlePanel, 2);
            Grid.SetRow(HeaderActions, 1);
            Grid.SetColumn(HeaderActions, 0);
            Grid.SetColumnSpan(HeaderActions, 2);
        }
        else
        {
            HeaderActionColumn.Width = GridLength.Auto;
            Grid.SetRow(TitlePanel, 0);
            Grid.SetColumn(TitlePanel, 0);
            Grid.SetColumnSpan(TitlePanel, 1);
            Grid.SetRow(HeaderActions, 0);
            Grid.SetColumn(HeaderActions, 1);
            Grid.SetColumnSpan(HeaderActions, 1);
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // The imported table is refreshed only by the explicit 导入 button.
        // No automatic background refresh: personal edits must survive.
        var preferences = await PreferencesStore.LoadAsync();
        _showNonCurrent = preferences.ScheduleShowNonCurrent;
        _hideWeekend = preferences.ScheduleHideWeekend;
        _schedule = await ScheduleStore.LoadAsync();
        if (_schedule is not null)
        {
            var (entries, deleted) = await _personalStore.LoadAsync(_schedule.SemesterId);
            _schedule = _schedule.WithPersonal(entries, deleted);
            var currentWeek = AcademicTermCalendar.CurrentWeek(_schedule);
            _currentWeek = currentWeek;
            _selectedWeek = currentWeek ??
                            Math.Clamp(_lastSelectedWeek, 1, Math.Max(1, _schedule.MaxWeek));
        }
        RenderAll();
        if (_schedule is not null) _ = LoadCalendarAsync();
    }

    /// <summary>读取校历以判断是否假期，并提供“假期”页（对照原版）。</summary>
    private async Task LoadCalendarAsync()
    {
        if (_schedule is null || _loadingCalendar) return;
        _loadingCalendar = true;
        try
        {
            var core = await CampusWebViewBootstrap.EnsureAsync(SessionWebView);
            await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core);
            await WebViewSessionStore.CaptureAsync(core, WebViewSessionStore.CampusAuthOrigins);
            CalendarTerm? term = null;
            try
            {
                var terms = await _calendarService.FetchTermsAsync(CancellationToken.None);
                var label = (_schedule.SemesterLabel ?? string.Empty).Trim();
                term = terms.FirstOrDefault(t => t.Label == label);
            }
            catch
            {
            }
            var data = await _calendarService.FetchCalendarAsync(term, CancellationToken.None);
            var today = DateTime.Now.Date;
            var current = data.Weeks.FirstOrDefault(week =>
                today >= week.StartDate.Date && today <= week.EndDate.Date);
            _isHoliday = current?.IsHoliday == true;
            if (current is { IsHoliday: false } && current.Week >= 1 && current.Week <= Math.Max(1, _schedule.MaxWeek))
            {
                _currentWeek = current.Week;
            }
            if (_isHoliday)
            {
                _currentWeek = null;
                _selectedWeek = _maxWeek + 1;
            }
            RenderAll();
        }
        catch
        {
            // 校历不可用时保持周视图（与未接校历前的行为一致）。
        }
        finally
        {
            _loadingCalendar = false;
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _importCts?.Cancel();
        base.OnNavigatedFrom(e);
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        await ImportSemesterAsync(
            null,
            "正在打开教务系统。如果尚未登录统一身份认证，请先在此窗口登录；只需登录一次，后续 Web 入口会复用会话。",
            _sourceClass);
    }

    private async Task ImportSemesterAsync(string? requestedSemesterId, string statusText, bool administrativeClass)
    {
        _sourceClass = administrativeClass;
        ApplySourceUi();
        if (_importing) return;
        _importing = true;
        ImportOverlay.Visibility = Visibility.Visible;
        ImportStatusText.Text = statusText;

        var cts = new CancellationTokenSource();
        _importCts = cts;
        try
        {
            var result = await _importer.ImportAsync(
                ImportWebView, requestedSemesterId, cts.Token, administrativeClass);
            // Never auto-refresh the imported table, and never drop personal
            // edits: the new remote table replaces only remote rows, while the
            // personal layer is re-attached untouched (Dart personal-source).
            // 班级课表是只读来源，不叠加个人层。
            AcademicSchedule merged;
            if (administrativeClass)
            {
                merged = result.Schedule;
            }
            else
            {
                var (entries, deleted) = await _personalStore.LoadAsync(result.Schedule.SemesterId);
                merged = result.Schedule.WithPersonal(entries, deleted);
            }
            await ScheduleStore.SaveAsync(merged, administrativeClass);
            if (ImportWebView.CoreWebView2 is { } core)
            {
                await WebViewSessionStore.CaptureAsync(
                    core,
                    WebViewSessionStore.CampusAuthOrigins
                        .Append("http://bkjw.chd.edu.cn")
                        .Append("https://bkjw.chd.edu.cn"));
            }

            _semesters = result.Semesters.ToList();
            _schedule = merged;
            _currentWeek = AcademicTermCalendar.CurrentWeek(result.Schedule);
            _selectedWeek = _currentWeek ?? FirstWeekWithCourses(result.Schedule);
            _lastSelectedWeek = _selectedWeek;
            ConflictSelections.Clear();
            RenderAll();
            _ = LoadCalendarAsync();
            ImportStatusText.Text = "课表导入完成。";
            await Task.Delay(350);
            ImportOverlay.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
            ImportOverlay.Visibility = Visibility.Collapsed;
        }
        catch (Exception error)
        {
            ImportStatusText.Text = error.Message;
        }
        finally
        {
            if (ReferenceEquals(_importCts, cts)) _importCts = null;
            cts.Dispose();
            _importing = false;
        }
    }

    private async void SwitchSemesterButton_Click(object sender, RoutedEventArgs e)
    {
        if (_schedule is null || _importing || XamlRoot is null) return;
        var semesters = _semesters
            .Where(semester => semester.Id.Trim().Length > 0)
            .ToList();
        if (semesters.Count == 0)
        {
            try
            {
                ImportOverlay.Visibility = Visibility.Visible;
                ImportStatusText.Text = "正在读取学期列表（如未登录请在窗口内完成统一身份认证）…";
                var cts = new CancellationTokenSource();
                _importCts = cts;
                try
                {
                    semesters = (await _importer.FetchSemestersAsync(ImportWebView, cts.Token)).ToList();
                }
                finally
                {
                    if (ReferenceEquals(_importCts, cts)) _importCts = null;
                    cts.Dispose();
                }
                _semesters = semesters;
                ImportOverlay.Visibility = Visibility.Collapsed;
            }
            catch (Exception error)
            {
                ImportStatusText.Text = error.Message;
                return;
            }
        }
        if (semesters.Count == 0)
        {
            WeekSummaryText.Text = "没有可切换的学期";
            return;
        }

        var currentId = _schedule.SemesterId.Trim();
        var options = new ComboBox { Header = "学期", MinWidth = 260 };
        options.ItemsSource = semesters
            .Select(semester => semester.Label.Length > 0 ? semester.Label : semester.Id)
            .ToList();
        var selectedIndex = semesters.FindIndex(semester => semester.Id == currentId);
        options.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "切换学期",
            Content = options,
            PrimaryButtonText = "切换",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (options.SelectedIndex < 0) return;
        var target = semesters[options.SelectedIndex];
        if (target.Id == currentId) return;
        await SwitchSemesterAsync(target.Id);
    }

    private async Task SwitchSemesterAsync(string semesterId)
    {
        if (_schedule is null) return;
        var cached = await ScheduleStore.LoadAsync(semesterId, _sourceClass);
        if (cached is not null)
        {
            if (!_sourceClass)
            {
                var (entries, deleted) = await _personalStore.LoadAsync(cached.SemesterId);
                cached = cached.WithPersonal(entries, deleted);
            }
            _schedule = cached;
            await ScheduleStore.SaveAsync(_schedule, _sourceClass);
            _currentWeek = AcademicTermCalendar.CurrentWeek(_schedule);
            _selectedWeek = _currentWeek ?? FirstWeekWithCourses(_schedule);
            _lastSelectedWeek = _selectedWeek;
            ConflictSelections.Clear();
            RenderAll();
            _ = LoadCalendarAsync();
            return;
        }
        await ImportSemesterAsync(
            semesterId,
            _sourceClass
                ? "正在获取所选学期的班级课表（如未登录请在窗口内完成统一身份认证）…"
                : "正在获取所选学期的课表（如未登录请在窗口内完成统一身份认证）…",
            _sourceClass);
    }

    private void CloseOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        _importCts?.Cancel();
        ImportOverlay.Visibility = Visibility.Collapsed;
    }

    private void WeekPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingWeek || WeekPicker.SelectedIndex < 0) return;
        // 0 = 全部，1..maxWeek = 周次（对照原版：第 0 页为“全部”）
        _selectedWeek = WeekPicker.SelectedIndex;
        _lastSelectedWeek = Math.Max(1, Math.Min(_selectedWeek, _maxWeek));
        RenderWeek();
    }

    private void PreviousWeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWeek <= 0) return;
        SetWeek(_selectedWeek - 1);
    }

    private void NextWeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWeek >= _maxWeek) return;
        SetWeek(_selectedWeek + 1);
    }

    private void ThisWeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentWeek is { } week) SetWeek(week);
    }

    private async void DisplayToggle_Click(object sender, RoutedEventArgs e)
    {
        _showNonCurrent = ShowNonCurrentItem.IsChecked;
        _hideWeekend = HideWeekendItem.IsChecked;
        try
        {
            var preferences = await PreferencesStore.LoadAsync();
            preferences.ScheduleShowNonCurrent = _showNonCurrent;
            preferences.ScheduleHideWeekend = _hideWeekend;
            await PreferencesStore.SaveAsync(preferences);
        }
        catch
        {
        }
        RenderWeek();
    }

    private async void ExportIcs_Click(object sender, RoutedEventArgs e)
    {
        if (_schedule is null || _exporting) return;
        if (_schedule.Entries.Count == 0 && _schedule.PersonalEntries.Count == 0)
        {
            ShowExportMessage("本学期没有课程，无法导出。", InfoBarSeverity.Warning);
            return;
        }
        var schedule = _schedule;
        string content;
        try
        {
            content = AcademicScheduleExportService.BuildIcs(schedule);
        }
        catch (AcademicScheduleExportException ex)
        {
            ShowExportMessage(ex.Message, InfoBarSeverity.Warning);
            return;
        }
        _exporting = true;
        try
        {
            var fileName = AcademicScheduleExportService.ExportBaseName(schedule) + ".ics";
            var path = await SaveToDownloadsAsync(fileName, System.Text.Encoding.UTF8.GetBytes(content));
            if (path is null)
            {
                ShowExportMessage("日历文件保存失败", InfoBarSeverity.Error);
                return;
            }
            var opened = false;
            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                opened = true;
            }
            catch
            {
            }
            ShowExportMessage(
                opened ? "日历文件已保存，正在打开日历应用" : "日历文件已保存，但未找到可导入日历的应用",
                InfoBarSeverity.Success);
        }
        catch
        {
            ShowExportMessage("日历文件导出失败，请重试", InfoBarSeverity.Error);
        }
        finally
        {
            _exporting = false;
        }
    }

    private void ShowExportMessage(string message, InfoBarSeverity severity)
    {
        ExportBar.Severity = severity;
        ExportBar.Message = message;
        ExportBar.IsOpen = true;
    }

    private static async Task<string?> SaveToDownloadsAsync(string fileName, byte[] bytes)
    {
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(downloads);
        var path = Path.Combine(downloads, fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var counter = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(downloads, $"{stem} ({counter++}){extension}");
        }
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    private void SetWeek(int week)
    {
        _selectedWeek = Math.Clamp(week, 0, _isHoliday ? _maxWeek + 1 : Math.Max(1, _maxWeek));
        _lastSelectedWeek = Math.Max(1, Math.Min(_selectedWeek, _maxWeek));
        _updatingWeek = true;
        try
        {
            WeekPicker.SelectedIndex = _selectedWeek;
        }
        finally
        {
            _updatingWeek = false;
        }
        RenderWeek();
    }

    private void RenderAll()
    {
        if (_schedule is not { Entries.Count: > 0 } schedule)
        {
            WeekToolbar.Visibility = Visibility.Collapsed;
            DayHeader.Visibility = Visibility.Collapsed;
            TimetableScroll.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Visible;
            EmptyText.Text = "还没有导入课表";
            SemesterText.Text = "尚未导入课表";
            return;
        }

        _maxWeek = Math.Max(1, schedule.MaxWeek);
        var lastPage = _isHoliday ? _maxWeek + 1 : _maxWeek;
        _selectedWeek = Math.Clamp(_selectedWeek, 0, lastPage);
        _lastSelectedWeek = Math.Max(1, Math.Min(_selectedWeek, _maxWeek));
        WeekToolbar.Visibility = Visibility.Visible;
        DayHeader.Visibility = Visibility.Visible;
        TimetableScroll.Visibility = Visibility.Visible;

        var label = string.IsNullOrWhiteSpace(schedule.SemesterLabel)
            ? schedule.SemesterId
            : schedule.SemesterLabel;
        SemesterText.Text =
            $"{label} · {schedule.Entries.Count} 项安排 · 导入于 {schedule.ImportedAt.ToLocalTime():MM-dd HH:mm}";

        _updatingWeek = true;
        try
        {
            var weekItems = new List<string> { "全部" };
            weekItems.AddRange(Enumerable.Range(1, _maxWeek).Select(week => $"第 {week} 周"));
            if (_isHoliday) weekItems.Add("假期");
            WeekPicker.ItemsSource = weekItems;
            WeekPicker.SelectedIndex = _selectedWeek;
        }
        finally
        {
            _updatingWeek = false;
        }
        RenderWeek();
    }

    private void RenderWeek()
    {
        if (_schedule is null) return;
        var effective = _schedule.EffectiveEntries().ToList();
        if (effective.Count == 0 && _schedule.Entries.Count == 0) return;

        _maxWeek = Math.Max(1, _schedule.MaxWeek);
        var lastPage = _isHoliday ? _maxWeek + 1 : _maxWeek;
        _selectedWeek = Math.Clamp(_selectedWeek, 0, lastPage);
        var holiday = _isHoliday && _selectedWeek == _maxWeek + 1;
        var showingAll = _selectedWeek == 0;
        PreviousWeekButton.IsEnabled = _selectedWeek > 0;
        NextWeekButton.IsEnabled = _selectedWeek < lastPage;
        ShowNonCurrentItem.IsChecked = _showNonCurrent;
        HideWeekendItem.IsChecked = _hideWeekend;
        ThisWeekButton.Visibility = _currentWeek is { } nowWeek && (showingAll || nowWeek != _selectedWeek)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var pool = ScheduleGrouping.Merge(effective);
        var current = holiday
            ? []
            : pool
                .Where(entry => showingAll ||
                                PersonalScheduleRules.IsVisibleInWeek(entry.Weeks, entry.PracticeWeeks, _selectedWeek))
                .OrderBy(entry => entry.Weekday)
                .ThenBy(entry => entry.StartPeriod)
                .ThenBy(entry => entry.CourseName)
                .ToList();

        var faded = new List<AcademicScheduleEntry>();
        if (!showingAll && !holiday && _showNonCurrent)
        {
            foreach (var entry in pool)
            {
                if (PersonalScheduleRules.IsVisibleInWeek(entry.Weeks, entry.PracticeWeeks, _selectedWeek)) continue;
                var hasFuture = entry.Weeks.Any(week => week > _selectedWeek) ||
                                entry.PracticeWeeks.Any(week => week > _selectedWeek);
                if (!hasFuture) continue;
                var covered = current.Any(other => PersonalScheduleRules.Overlaps(
                    other.Weekday, other.StartPeriod, other.EndPeriod,
                    entry.Weekday, entry.StartPeriod, entry.EndPeriod));
                if (covered) continue;
                faded.Add(entry);
            }
            faded = faded
                .OrderBy(entry => entry.Weekday)
                .ThenBy(entry => entry.StartPeriod)
                .ThenBy(entry => entry.CourseName)
                .ToList();
        }

        var uniqueCourses = current
            .Select(entry => string.IsNullOrWhiteSpace(entry.CourseCode)
                ? entry.CourseName
                : entry.CourseCode)
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        if (holiday)
        {
            WeekSummaryText.Text = "假期";
        }
        else if (showingAll)
        {
            WeekSummaryText.Text = $"全部 · {uniqueCourses} 门课 · {current.Count} 个安排";
        }
        else
        {
            var fadedSuffix = _showNonCurrent && faded.Count > 0 ? $" · {faded.Count} 项非本周" : string.Empty;
            WeekSummaryText.Text = current.Count == 0
                ? "本周没有课程" + fadedSuffix
                : $"{uniqueCourses} 门课 · {current.Count} 个安排{fadedSuffix}";
        }
        EmptyText.Text = holiday
            ? "假期中"
            : showingAll ? "本学期没有课程" : $"第 {_selectedWeek} 周没有课程";
        EmptyText.Visibility = current.Count == 0 && faded.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        var weekdays = _hideWeekend
            ? new[] { 1, 2, 3, 4, 5 }
            : new[] { 1, 2, 3, 4, 5, 6, 7 };
        UpdateDayHeaders(_schedule, weekdays, showingAll || holiday);
        BuildWeekGrid(_schedule, current, faded, weekdays);
    }

    private void TimetableScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        HeaderScroll.ChangeView(TimetableScroll.HorizontalOffset, null, null, true);
    }

    private void UpdateDayHeaders(AcademicSchedule schedule, IReadOnlyList<int> weekdays, bool showingAll)
    {
        var headers = new[]
        {
            DayHeaderMon, DayHeaderTue, DayHeaderWed, DayHeaderThu,
            DayHeaderFri, DayHeaderSat, DayHeaderSun,
        };
        var today = DateOnly.FromDateTime(DateTime.Now);
        for (var index = 0; index < headers.Length; index++)
        {
            var weekday = index + 1;
            var visible = weekdays.Contains(weekday);
            headers[index].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            DayHeader.ColumnDefinitions[index + 1].Width = visible
                ? new GridLength(1, GridUnitType.Star)
                : new GridLength(0);
            if (!visible) continue;
            var date = showingAll ? null : AcademicTermCalendar.DateFor(schedule, _selectedWeek, weekday);
            headers[index].Text = date is { } value
                ? $"{DayLabels[index]}\n{value.Month}/{value.Day}"
                : DayLabels[index];
            headers[index].FontWeight = !showingAll && date is { } day && day == today
                ? FontWeights.Bold
                : FontWeights.SemiBold;
        }
    }

    private void BuildWeekGrid
(
        AcademicSchedule schedule,
        IReadOnlyList<AcademicScheduleEntry> current,
        IReadOnlyList<AcademicScheduleEntry> faded,
        IReadOnlyList<int> weekdays)
    {
        TimetableGrid.Children.Clear();
        TimetableGrid.ColumnDefinitions.Clear();
        TimetableGrid.RowDefinitions.Clear();

        TimetableGrid.MinWidth = PeriodLabelWidth + weekdays.Count * 88;
        DayHeader.MinWidth = PeriodLabelWidth + weekdays.Count * 88;
        TimetableGrid.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(PeriodLabelWidth) });
        for (var day = 0; day < weekdays.Count; day++)
        {
            TimetableGrid.ColumnDefinitions.Add(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var all = current.Concat(faded).ToList();
        var maxPeriod = Math.Max(11, all.Count == 0 ? 11 : all.Max(entry => entry.EndPeriod));
        for (var period = 1; period <= maxPeriod; period++)
        {
            TimetableGrid.RowDefinitions.Add(
                new RowDefinition { Height = new GridLength(PeriodHeight) });
        }

        var gridLine = new SolidColorBrush(Color.FromArgb(0x20, 140, 148, 160));
        for (var row = 0; row < maxPeriod; row++)
        {
            for (var column = 0; column < weekdays.Count + 1; column++)
            {
                var cell = new Border
                {
                    BorderBrush = gridLine,
                    BorderThickness = new Thickness(0, 0, 1, 1),
                    IsHitTestVisible = false,
                };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                TimetableGrid.Children.Add(cell);
            }
        }

        for (var period = 1; period <= maxPeriod; period++)
        {
            var label = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 2,
            };
            label.Children.Add(new TextBlock
            {
                Text = $"第 {period} 节",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var time = period <= PeriodTimes.Length
                ? PeriodTimes[period - 1]
                : string.Empty;
            label.Children.Add(new TextBlock
            {
                Text = time,
                FontSize = 10,
                Opacity = 0.55,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            Grid.SetRow(label, period - 1);
            Grid.SetColumn(label, 0);
            TimetableGrid.Children.Add(label);
        }

        var dark = ActualTheme == ElementTheme.Dark;
        var weekdayColumns = new Dictionary<int, int>();
        for (var index = 0; index < weekdays.Count; index++)
            weekdayColumns[weekdays[index]] = index + 1;
        var fadedSet = faded.ToHashSet();
        foreach (var group in ScheduleGrouping.GroupByOverlap(current.Concat(faded)))
        {
            if (!weekdayColumns.TryGetValue(group.Weekday, out var dayColumn)) continue;
            var groupKey = ScheduleGrouping.GroupKey(group);
            var entry = group.Entries.FirstOrDefault(item =>
                ConflictSelections.TryGetValue(groupKey, out var selectedKey) &&
                ScheduleGrouping.EntryKey(item) == selectedKey) ?? group.Entries[0];
            var isFaded = group.Entries.All(fadedSet.Contains);
            var row = Math.Clamp(group.StartPeriod, 1, maxPeriod) - 1;
            var span = Math.Clamp(group.EndPeriod, group.StartPeriod, maxPeriod) - group.StartPeriod + 1;
            if (span < 1) span = 1;

            var key = string.IsNullOrWhiteSpace(entry.CourseCode)
                ? entry.CourseName
                : entry.CourseCode;
            var colorIndex = StableColorIndex(key, LightBackgrounds.Length);
            var background = dark
                ? ColorFromArgb(DarkBackgrounds[colorIndex])
                : ColorFromArgb(LightBackgrounds[colorIndex]);
            var foreground = dark
                ? Color.FromArgb(0xFF, 0xF2, 0xF4, 0xF7)
                : ColorFromArgb(LightForegrounds[colorIndex]);

            var caption = new StackPanel { Spacing = 1 };
            caption.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.CourseName) ? "未命名课程" : entry.CourseName,
                FontSize = span >= 2 ? 12 : 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(foreground),
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 3,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!string.IsNullOrWhiteSpace(entry.Location))
            {
                caption.Children.Add(new TextBlock
                {
                    Text = entry.Location,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(foreground) { Opacity = 0.86 },
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            if (span >= 2 && !string.IsNullOrWhiteSpace(entry.Teacher))
            {
                caption.Children.Add(new TextBlock
                {
                    Text = entry.Teacher,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(foreground) { Opacity = 0.72 },
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            if (group.Entries.Count > 1)
            {
                caption.Children.Add(new TextBlock
                {
                    Text = $"{group.Entries.Count}门冲突",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(foreground) { Opacity = 0.72 },
                    TextWrapping = TextWrapping.NoWrap,
                });
            }
            else if (isFaded)
            {
                caption.Children.Add(new TextBlock
                {
                    Text = "非本周",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(foreground) { Opacity = 0.72 },
                    TextWrapping = TextWrapping.NoWrap,
                });
            }

            var block = new Border
            {
                Background = new SolidColorBrush(background),
                BorderBrush = new SolidColorBrush(foreground) { Opacity = 0.28 },
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(3, 3, 3, 3),
                Child = caption,
            };
            ToolTipService.SetToolTip(block,
                $"{entry.CourseName}\n{DayLabels[entry.Weekday - 1]} · 第 {group.StartPeriod}-{group.EndPeriod} 节\n{entry.WeeksText}\n{entry.Teacher} {entry.Location}".Trim());
            block.Tapped += async (_, _) =>
            {
                if (group.Entries.Count == 1) await ShowEntryAsync(group.Entries[0]);
                else await ShowGroupAsync(group);
            };
            Grid.SetRow(block, row);
            Grid.SetColumn(block, dayColumn);
            Grid.SetRowSpan(block, span);
            TimetableGrid.Children.Add(block);
        }
        DispatcherQueue.TryEnqueue(() => TimetableScroll.ChangeView(null, 0, null, true));
    }

    private async Task ShowEntryAsync(AcademicScheduleEntry entry)
    {
        if (XamlRoot is null) return;
        var content = new StackPanel { Spacing = 8 };
        BuildEntryDetails(content, entry);
        content.Children.Add(BuildEntryActions(entry, () => _entryDialog?.Hide()));
        _entryDialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = entry.CourseName,
            Content = content,
            CloseButtonText = "关闭",
        };
        await _entryDialog.ShowAsync();
    }

    private async Task ShowGroupAsync(ScheduleCellGroup group)
    {
        if (XamlRoot is null) return;
        var courses = group.Entries.ToList();
        var groupKey = ScheduleGrouping.GroupKey(group);
        var selectedIndex = courses.FindIndex(item =>
            ConflictSelections.TryGetValue(groupKey, out var key) &&
            ScheduleGrouping.EntryKey(item) == key);
        if (selectedIndex < 0) selectedIndex = 0;

        var content = new StackPanel { Spacing = 8 };
        var detailHost = new StackPanel { Spacing = 8 };
        var actionHost = new StackPanel();
        content.Children.Add(detailHost);
        content.Children.Add(actionHost);
        content.Children.Add(new TextBlock
        {
            Text = "时间冲突课程",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 8, 0, 0),
        });
        var options = new RadioButtons();
        options.ItemsSource = courses
            .Select(item =>
                $"{item.CourseName} · {DayLabels[item.Weekday - 1]} 第 {item.StartPeriod}-{item.EndPeriod} 节")
            .ToList();
        content.Children.Add(options);

        var applying = false;
        void Apply(int index)
        {
            selectedIndex = index;
            var current = courses[index];
            ConflictSelections[groupKey] = ScheduleGrouping.EntryKey(current);
            detailHost.Children.Clear();
            BuildEntryDetails(detailHost, current);
            actionHost.Children.Clear();
            actionHost.Children.Add(BuildEntryActions(current, () => _entryDialog?.Hide()));
            RenderWeek();
        }

        options.SelectionChanged += (_, _) =>
        {
            if (applying || options.SelectedIndex < 0 || options.SelectedIndex == selectedIndex) return;
            Apply(options.SelectedIndex);
        };

        applying = true;
        options.SelectedIndex = selectedIndex;
        applying = false;
        Apply(selectedIndex);

        _entryDialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "时间冲突课程",
            Content = new ScrollViewer { Content = content, MaxHeight = 520 },
            CloseButtonText = "关闭",
        };
        await _entryDialog.ShowAsync();
    }

    private void BuildEntryDetails(StackPanel content, AcademicScheduleEntry entry)
    {
        if (_selectedWeek > 0 && !PersonalScheduleRules.IsVisibleInWeek(entry.Weeks, entry.PracticeWeeks, _selectedWeek))
        {
            content.Children.Add(new TextBlock { Text = "非本周课程", FontSize = 12, Opacity = 0.65 });
        }
        AddDetail(content, "时间", $"{DayLabels[entry.Weekday - 1]} · 第 {entry.StartPeriod}-{entry.EndPeriod} 节");
        AddDetail(content, "周次", entry.WeeksText);
        if (entry.PracticeWeeks.Count > 0)
            AddDetail(content, "实践周", string.Join("、", entry.PracticeWeeks));
        if (!string.IsNullOrWhiteSpace(entry.Teacher)) AddDetail(content, "教师", entry.Teacher);
        if (!string.IsNullOrWhiteSpace(entry.Location)) AddDetail(content, "地点", entry.Location);
        if (!string.IsNullOrWhiteSpace(entry.CourseCode)) AddDetail(content, "课程代码", entry.CourseCode);
        if (_sourceClass && _schedule is not null)
        {
            var sources = ScheduleGrouping.DistinctSources(_schedule.Entries, entry);
            if (sources.Count > 1)
            {
                content.Children.Add(new TextBlock
                {
                    Text = "授课安排",
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 4, 0, 0),
                });
                foreach (var (teacher, weeksText, location) in sources)
                {
                    AddDetail(content, "教师", teacher.Length > 0 ? teacher : "—");
                    AddDetail(content, "周次", weeksText.Length > 0 ? weeksText : "每周");
                    AddDetail(content, "地点", location.Length > 0 ? location : "—");
                }
            }
        }

        var companions = _schedule?.EffectiveEntries()
            .Where(other => !string.Equals(other.SourceId, entry.SourceId, StringComparison.Ordinal))
            .Where(other => SameCourse(other, entry))
            .Where(other => !PersonalScheduleRules.IsVisibleInWeek(
                other.Weeks, other.PracticeWeeks, _selectedWeek))
            .ToList() ?? [];
        if (companions.Count > 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = "非本周课程",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 0),
            });
            foreach (var companion in companions)
            {
                AddDetail(content, "时间",
                    $"{DayLabels[companion.Weekday - 1]} · 第 {companion.StartPeriod}-{companion.EndPeriod} 节");
                AddDetail(content, "周次", companion.WeeksText);
                if (!string.IsNullOrWhiteSpace(companion.Teacher)) AddDetail(content, "教师", companion.Teacher);
                if (!string.IsNullOrWhiteSpace(companion.Location)) AddDetail(content, "地点", companion.Location);
            }
        }
    }

    private StackPanel BuildEntryActions(AcademicScheduleEntry entry, Action hideDialog)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var recordButton = new Button { Content = "课程记录" };
        recordButton.Click += (_, _) =>
        {
            hideDialog();
            var schedule = _schedule;
            if (schedule is null) return;
            Frame.Navigate(
                typeof(CourseRecordPage),
                new CourseRecordContext(
                    schedule.SemesterId,
                    CourseRecordStore.CourseKeyFor(schedule.SemesterId, entry),
                    entry.CourseName,
                    RecordDate(entry)));
        };
        row.Children.Add(recordButton);
        if (!string.IsNullOrWhiteSpace(entry.Location))
        {
            var mapButton = new Button { Content = "在地图中查看" };
            mapButton.Click += (_, _) =>
            {
                hideDialog();
                Frame.Navigate(typeof(MyChu_WinUI.Features.CampusMap.MapPage), entry.Location.Trim());
            };
            row.Children.Add(mapButton);
        }
        var editButton = new Button { Content = "编辑课程" };
        editButton.Click += (_, _) => { hideDialog(); OpenEditor(entry); };
        row.Children.Add(editButton);
        var deleteButton = new Button { Content = "从我的课表删除" };
        deleteButton.Click += async (_, _) =>
        {
            hideDialog();
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "删除这门课程？",
                Content = "删除只影响你的个人课表，之后可以通过恢复原始课表找回远程课程。",
                PrimaryButtonText = "删除",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await confirm.ShowAsync() == ContentDialogResult.Primary) RemoveEntry(entry.SourceId);
        };
        row.Children.Add(deleteButton);
        if (_sourceClass)
        {
            // 班级课表为只读来源（对照原版 isReadOnlySource）：只保留地图入口。
            var map = row.Children.OfType<Button>()
                .FirstOrDefault(button => (string)button.Content == "在地图中查看");
            row.Children.Clear();
            if (map is not null) row.Children.Add(map);
        }
        return row;
    }

    private ContentDialog? _entryDialog;
    private bool _savingPersonal;

    private async void RemoveEntry(string sourceId)
    {
        if (_schedule is null || _savingPersonal || _sourceClass) return;
        _savingPersonal = true;
        try
        {
            var (entries, deleted) = await _personalStore.LoadAsync(_schedule.SemesterId);
            if (sourceId.StartsWith("personal:", StringComparison.Ordinal))
            {
                var key = sourceId["personal:".Length..];
                entries.RemoveAll(p => p.SourceId.Length == 0 &&
                    $"personal:{p.CourseName}:{p.Weekday}:{p.StartPeriod}" == sourceId);
            }
            else if (!deleted.Contains(sourceId)) deleted.Add(sourceId);
            var saved = await _personalStore.SaveAsync(entries, deleted, _schedule.SemesterId);
            if (!saved) { WeekSummaryText.Text = "未能保存到本机，请重试。"; return; }
            _schedule = _schedule.WithPersonal(entries, deleted);
            RenderAll();
        }
        finally { _savingPersonal = false; }
    }

    private async void AddCourseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_schedule is null || _sourceClass)
        {
            WeekSummaryText.Text = "请先从教务导入课表，再添加个人课程。";
            return;
        }
        OpenEditor(new AcademicScheduleEntry(
            string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
            1, 1, 1, string.Empty, [], []));
    }

    private async void RestoreOriginal_Click(object sender, RoutedEventArgs e)
    {
        if (_schedule is null || _sourceClass) return;
        if (XamlRoot is not null)
        {
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "恢复原始课表？",
                Content = "本学期的课程修改、新增和删除记录都会清除，远程课表内容会重新显示。",
                PrimaryButtonText = "恢复",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
        }
        var saved = await _personalStore.SaveAsync([], [], _schedule.SemesterId);
        if (!saved) { WeekSummaryText.Text = "未能保存到本机，请重试。"; return; }
        _schedule = _schedule.WithPersonal([], []);
        RenderAll();
        WeekSummaryText.Text = "已恢复原始课表。";
    }

    private void OpenEditor(AcademicScheduleEntry entry)
    {
        if (_schedule is null || XamlRoot is null || _sourceClass) return;
        var schedule = _schedule;
        var name = new TextBox { Header = "课程名", Text = entry.CourseName };
        var teacher = new TextBox { Header = "教师", Text = entry.Teacher };
        var location = new TextBox { Header = "地点", Text = entry.Location };
        var weekday = new ComboBox { Header = "星期", MinWidth = 140 };
        weekday.ItemsSource = DayLabels;
        weekday.SelectedIndex = Math.Clamp(entry.Weekday - 1, 0, 6);
        var start = new NumberBox { Header = "开始节次", Value = entry.StartPeriod, Minimum = 1, Maximum = 11, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var end = new NumberBox { Header = "结束节次", Value = entry.EndPeriod, Minimum = 1, Maximum = 11, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var weeks = new TextBox { Header = "周次（如 1-8 或 1,3,5，留空表示每周）", Text = PersonalScheduleRules.NormalizeWeeksText(entry.Weeks) };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(name);
        panel.Children.Add(teacher);
        panel.Children.Add(location);
        panel.Children.Add(weekday);
        panel.Children.Add(start);
        panel.Children.Add(end);
        panel.Children.Add(weeks);
        var editor = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = entry.SourceId.StartsWith("personal:", StringComparison.Ordinal) ? "编辑课程" : "调课/添加课程",
            Content = new ScrollViewer { Content = panel, MaxHeight = 480 },
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
        };
        _ = ShowEditorAsync();

        async Task ShowEditorAsync()
        {
            var result = await editor.ShowAsync();
            if (result != ContentDialogResult.Primary) return;
            var editedName = name.Text.Trim();
            if (editedName.Length == 0)
            {
                WeekSummaryText.Text = "请填写课程名";
                return;
            }
            var weeksList = PersonalScheduleRules.ParseWeeks(weeks.Text, Math.Max(1, schedule.MaxWeek));
            if (weeksList is null)
            {
                WeekSummaryText.Text = "周次格式不正确，请使用 1-8 或 1,3,5";
                return;
            }
            var editedStart = double.IsNaN(start.Value) ? 1 : (int)start.Value;
            var editedEnd = double.IsNaN(end.Value) ? editedStart : (int)end.Value;
            if (editedStart > editedEnd)
            {
                WeekSummaryText.Text = "结束节次不能早于开始节次";
                return;
            }
            var weeksText = weeksList;
            var isPersonalAddition = entry.SourceId.StartsWith("personal:", StringComparison.Ordinal);
            var editedTeacher = teacher.Text.Trim();
            var editedLocation = location.Text.Trim();
            var editedWeekday = weekday.SelectedIndex + 1;
            var candidate = new AcademicScheduleEntry(
                entry.SourceId, string.Empty, string.Empty, editedName, editedTeacher, editedLocation,
                editedWeekday, editedStart, editedEnd, string.Empty, weeksText, []);
            if (_schedule is not null && PersonalScheduleRules.Conflicts(
                    schedule.EffectiveEntries(), candidate, entry.SourceId,
                    Math.Max(1, schedule.MaxWeek)))
            {
                var conflict = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = "存在时间冲突",
                    Content = "这门课程与已有课程的星期、节次和周次重叠，仍要保存吗？",
                    PrimaryButtonText = "仍然保存",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Close,
                };
                if (await conflict.ShowAsync() != ContentDialogResult.Primary) return;
            }
            var sourceId = entry.SourceId;
            var (entries, deleted) = await _personalStore.LoadAsync(schedule.SemesterId);
            var existing = entries.FirstOrDefault(p =>
                (p.SourceId.Length > 0 && p.SourceId == sourceId) ||
                (p.SourceId.Length == 0 && $"personal:{p.CourseName}:{p.Weekday}:{p.StartPeriod}" == sourceId));
            var updated = new PersonalScheduleEntry
            {
                SourceId = isPersonalAddition ? string.Empty : sourceId,
                CourseName = editedName,
                Teacher = editedTeacher,
                Location = editedLocation,
                Weekday = editedWeekday,
                StartPeriod = editedStart,
                EndPeriod = editedEnd,
                Weeks = weeksText,
            };
            if (existing is not null) entries[entries.IndexOf(existing)] = updated;
            else entries.Add(updated);
            var saved = await _personalStore.SaveAsync(entries, deleted, schedule.SemesterId);
            if (!saved) { WeekSummaryText.Text = "未能保存到本机，请重试。"; return; }
            _schedule = schedule.WithPersonal(entries, deleted);
            RenderAll();
        }
    }

    private DateOnly RecordDate(AcademicScheduleEntry entry)
    {
        var weekday = Math.Clamp(entry.Weekday, 1, 7);
        DateOnly? monday = null;
        if (_schedule is not null && _selectedWeek > 0 && _selectedWeek <= Math.Max(1, _schedule.MaxWeek))
        {
            monday = AcademicTermCalendar.DateFor(_schedule, _selectedWeek, 1);
        }
        if (monday is null)
        {
            var today = DateOnly.FromDateTime(East8Time.NowWall);
            var offset = ((int)today.DayOfWeek + 6) % 7;
            monday = today.AddDays(-offset);
        }
        return monday.Value.AddDays(weekday - 1);
    }

    private static void AddDetail(StackPanel panel, string label, string value)
    {
        panel.Children.Add(new TextBlock
        {
            Text = $"{label}：{value}",
            TextWrapping = TextWrapping.Wrap,
        });
    }

    private static bool SameCourse(AcademicScheduleEntry left, AcademicScheduleEntry right)
    {
        if (!string.IsNullOrWhiteSpace(left.CourseCode) && !string.IsNullOrWhiteSpace(right.CourseCode))
        {
            return string.Equals(left.CourseCode.Trim(), right.CourseCode.Trim(),
                StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(left.CourseName.Trim(), right.CourseName.Trim(), StringComparison.Ordinal);
    }

    private static int FirstWeekWithCourses(AcademicSchedule schedule)
    {
        var weeks = schedule.Entries
            .SelectMany(entry => entry.Weeks.Concat(entry.PracticeWeeks))
            .Where(week => week > 0);
        return weeks.DefaultIfEmpty(1).Min();
    }

    private static int StableColorIndex(string key, int colorCount)
    {
        var hash = 0;
        foreach (var character in key.Trim())
        {
            hash = unchecked(hash * 31 + character);
            hash &= 0x7fffffff;
        }
        return colorCount <= 0 ? 0 : hash % colorCount;
    }

    private static Color ColorFromArgb(uint value) => Color.FromArgb(
        (byte)(value >> 24),
        (byte)(value >> 16),
        (byte)(value >> 8),
        (byte)value);
}
