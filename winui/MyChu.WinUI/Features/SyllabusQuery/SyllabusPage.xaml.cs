using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Features.CampusMap;

namespace MyChu_WinUI.Features.SyllabusQuery;

/// <summary>Port of the Flutter academic_syllabus_page.dart.</summary>
public sealed partial class SyllabusPage : Page
{
    private const int InitialAutoLoadPages = 3;

    private readonly EamsSyllabusFetcher _fetcher = new();
    private List<SyllabusSemesterOption> _semesters = [];
    private string? _selectedSemester;
    private List<SyllabusCourseRow> _rows = [];
    private int _pageNo;
    private bool _hasMore;
    private int _total;
    private bool _loading = true;
    private bool _loadingMore;
    private string? _error;
    private string? _loadMoreError;
    private int _generation;
    private int _autoLoadedPages = 1;
    private bool _updatingSemester;
    private bool _initialized;
    private SyllabusSearchFilters _filters = new();

    public SyllabusPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_initialized) return;
        _initialized = true;
        _ = LoadInitialAsync();
    }

    // ---------- initial / refresh ----------

    private async Task LoadInitialAsync()
    {
        var generation = ++_generation;
        _loading = true;
        _error = null;
        _loadMoreError = null;
        Render();
        try
        {
            var (semesters, _) = await _fetcher.FetchSemestersAsync(HiddenWebView, CancellationToken.None);
            if (generation != _generation) return;
            var sorted = SyllabusParser.SortNewestFirst(semesters);
            _semesters = sorted;
            var semesterId = sorted.Count > 0 ? sorted[0].Id : null;
            if (semesterId is null) throw new SyllabusQueryException("未找到排课查询学期");
            _selectedSemester = semesterId;
            UpdateSemesterCombo(generation);
            if (generation != _generation) return;
            var page = await _fetcher.SearchAsync(HiddenWebView, semesterId, _filters, 1, CancellationToken.None);
            if (generation != _generation) return;
            ApplyPage(page, replace: true);
            _loading = false;
            Render();
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            _error = ErrorText(error);
            _loading = false;
            Render();
        }
        if (_hasMore && _error is null) _ = AutoLoadMoreAsync();
    }

    private void UpdateSemesterCombo(int generation)
    {
        _updatingSemester = true;
        try
        {
            SemesterCombo.ItemsSource = _semesters.Select(option => option.Label).ToList();
            var index = _semesters.FindIndex(option => option.Id == _selectedSemester);
            SemesterCombo.SelectedIndex = index >= 0 ? index : 0;
        }
        finally
        {
            _updatingSemester = false;
        }
    }

    private async Task SearchFirstPageAsync(SyllabusSearchFilters filters)
    {
        var semesterId = _selectedSemester;
        if (semesterId is null) return;
        var generation = ++_generation;
        _loading = true;
        _error = null;
        _loadMoreError = null;
        Render();
        try
        {
            var page = await _fetcher.SearchAsync(HiddenWebView, semesterId, filters, 1, CancellationToken.None);
            if (generation != _generation) return;
            ApplyPage(page, replace: true);
            _loading = false;
            Render();
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            _error = ErrorText(error);
            _loading = false;
            Render();
        }
        if (_hasMore && _error is null) _ = AutoLoadMoreAsync();
    }

    private void ApplyPage(SyllabusPageData page, bool replace)
    {
        _rows = replace ? page.Rows.ToList() : _rows.Concat(page.Rows).ToList();
        _pageNo = page.PageNo;
        _hasMore = page.HasMore;
        _total = page.Total;
        if (replace) _autoLoadedPages = 1;
    }

    private async Task AutoLoadMoreAsync()
    {
        while (_autoLoadedPages < InitialAutoLoadPages && _hasMore && _loadMoreError is null)
            await LoadMoreAsync(automatic: true);
    }

    private async Task LoadMoreAsync(bool automatic = false)
    {
        if (_loading || _loadingMore || !_hasMore) return;
        if (automatic && _autoLoadedPages >= InitialAutoLoadPages) return;
        var generation = _generation;
        var semesterId = _selectedSemester;
        if (semesterId is null) return;
        var nextPage = _pageNo + 1;
        _loadingMore = true;
        _loadMoreError = null;
        Render();
        try
        {
            var page = await _fetcher.SearchAsync(HiddenWebView, semesterId, _filters, nextPage, CancellationToken.None);
            if (generation != _generation) return;
            _rows.AddRange(page.Rows);
            _pageNo = page.PageNo;
            _hasMore = page.HasMore;
            _total = page.Total;
            if (automatic) _autoLoadedPages++;
            _loadingMore = false;
            Render();
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            _loadMoreError = ErrorText(error);
            _loadingMore = false;
            Render();
            return;
        }
        if (automatic && _hasMore && _autoLoadedPages < InitialAutoLoadPages)
            await LoadMoreAsync(automatic: true);
    }

    private static string ErrorText(Exception error) => error switch
    {
        SyllabusAuthException => "教务系统登录状态已失效，请重新登录后重试。",
        SyllabusQueryException => error.Message,
        _ => "排课查询暂时无法加载，请稍后重试。",
    };

    // ---------- rendering ----------

    private void Render()
    {
        TotalText.Text = _total > 0 ? $"共 {_total} 门课程" : string.Empty;
        CoursesHost.Children.Clear();
        LoadMoreButton.Visibility = Visibility.Collapsed;
        LoadMoreErrorText.Visibility = Visibility.Collapsed;
        RetryButton.Visibility = Visibility.Collapsed;
        ListStateText.Visibility = Visibility.Collapsed;

        if (_loading && _rows.Count == 0)
        {
            StatusText.Text = "正在读取排课数据…";
            ListStateText.Text = "加载中…";
            ListStateText.Visibility = Visibility.Visible;
            return;
        }
        if (_error is not null && _rows.Count == 0)
        {
            StatusText.Text = "";
            ListStateText.Text = _error;
            ListStateText.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Visible;
            return;
        }
        if (_rows.Count == 0)
        {
            StatusText.Text = "";
            ListStateText.Text = "暂无排课数据";
            ListStateText.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Visible;
            return;
        }

        StatusText.Text = _loading ? "正在读取排课数据…" : "按学期查询全校课程与上课时间。";
        foreach (var row in _rows) CoursesHost.Children.Add(CreateCourseCard(row));
        LoadMoreButton.Visibility = _hasMore ? Visibility.Visible : Visibility.Collapsed;
        if (_loadMoreError is not null)
        {
            LoadMoreErrorText.Text = _loadMoreError;
            LoadMoreErrorText.Visibility = Visibility.Visible;
        }
    }

    private FrameworkElement CreateCourseCard(SyllabusCourseRow row)
    {
        var header = new StackPanel { Spacing = 2 };
        header.Children.Add(new TextBlock
        {
            Text = row.CourseName.Length > 0 ? row.CourseName : row.CourseSequence,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        var idLine = string.Join(" · ", new[] { row.CourseSequence, row.CourseCode }
            .Where(value => value.Length > 0));
        if (idLine.Length > 0)
        {
            header.Children.Add(new TextBlock
            {
                Text = idLine,
                FontSize = 12,
                Opacity = 0.75,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        var subtitleParts = new[] { row.Category, row.TeachClass, row.Teachers, row.Language, row.Campus }
            .Where(value => value.Length > 0).ToList();
        if (subtitleParts.Count > 0)
        {
            header.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", subtitleParts),
                FontSize = 12,
                Opacity = 0.85,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        var metaParts = new List<string>
        {
            $"实际 {row.ActualCount}",
            $"上限 {row.LimitCount}",
            $"{row.Credits} 学分",
            row.PeriodPerWeek,
            row.WeekState,
        }.Where(value => value.Length > 0).ToList();
        if (metaParts.Count > 0)
        {
            header.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", metaParts),
                FontSize = 12,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var content = new StackPanel { Spacing = 6 };
        if (row.ScheduleEntries.Count == 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = "暂无排课安排",
                Opacity = 0.7,
                Margin = new Thickness(8, 4, 8, 8),
            });
        }
        else
        {
            foreach (var entry in row.ScheduleEntries)
                content.Children.Add(CreateScheduleRow(entry));
        }

        return new Expander
        {
            Header = header,
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = false,
        };
    }

    private FrameworkElement CreateScheduleRow(SyllabusScheduleEntry entry)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var weekday = new TextBlock
        {
            Text = entry.WeekdayLabel,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8, 2, 0, 0),
        };
        grid.Children.Add(weekday);

        var detailParts = new[] { entry.Teachers, entry.PeriodText, entry.WeeksText }
            .Where(value => value.Length > 0).ToList();
        var textPanel = new StackPanel { Spacing = 2 };
        textPanel.Children.Add(new TextBlock
        {
            Text = detailParts.Count > 0 ? string.Join(" · ", detailParts) : entry.RawText,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
        });
        if (detailParts.Count > 0 && entry.Location.Length > 0)
        {
            textPanel.Children.Add(new TextBlock
            {
                Text = entry.Location,
                FontSize = 12,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        Grid.SetColumn(textPanel, 1);
        grid.Children.Add(textPanel);

        if (entry.Location.Length > 0)
        {
            var mapButton = new Button
            {
                Padding = new Thickness(8, 4, 8, 4),
                VerticalAlignment = VerticalAlignment.Top,
            };
            var icon = new FontIcon { Glyph = "\uE81D", FontSize = 14 };
            ToolTipService.SetToolTip(mapButton, "在地图中查看");
            mapButton.Content = icon;
            var location = entry.Location;
            mapButton.Click += (_, _) => Frame.Navigate(typeof(MapPage), location);
            Grid.SetColumn(mapButton, 2);
            grid.Children.Add(mapButton);
        }
        return grid;
    }

    // ---------- handlers ----------

    private async void SemesterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSemester || SemesterCombo.SelectedIndex < 0 ||
            SemesterCombo.SelectedIndex >= _semesters.Count) return;
        var semesterId = _semesters[SemesterCombo.SelectedIndex].Id;
        if (semesterId == _selectedSemester) return;
        _selectedSemester = semesterId;
        await SearchFirstPageAsync(_filters);
    }

    private async void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        var lessonNo = new TextBox { Header = "课程序号", Text = _filters.LessonNo };
        var courseName = new TextBox { Header = "课程名称", Text = _filters.CourseName };
        var courseCode = new TextBox { Header = "课程代码", Text = _filters.CourseCode };
        var courseType = new TextBox { Header = "课程类别", Text = _filters.CourseTypeName };
        var teachClass = new TextBox { Header = "教学班", Text = _filters.TeachClassName };
        var teacher = new TextBox { Header = "教师", Text = _filters.TeacherName };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "筛选条件", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(lessonNo);
        panel.Children.Add(courseName);
        panel.Children.Add(courseCode);
        panel.Children.Add(courseType);
        panel.Children.Add(teachClass);
        panel.Children.Add(teacher);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "筛选条件",
            Content = new ScrollViewer { Content = panel, MaxHeight = 480 },
            PrimaryButtonText = "查询",
            CloseButtonText = "取消",
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        _filters = new SyllabusSearchFilters(
            lessonNo.Text.Trim(),
            courseCode.Text.Trim(),
            courseName.Text.Trim(),
            courseType.Text.Trim(),
            teachClass.Text.Trim(),
            teacher.Text.Trim());
        await SearchFirstPageAsync(_filters);
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadInitialAsync();
    }

    private void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0 && _selectedSemester is null)
            _ = LoadInitialAsync();
        else if (_error is not null && _rows.Count == 0)
            _ = SearchFirstPageAsync(_filters);
        else
            _ = LoadMoreAsync();
    }

    private void LoadMoreButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadMoreAsync();
    }
}
