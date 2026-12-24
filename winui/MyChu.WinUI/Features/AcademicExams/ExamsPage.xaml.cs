using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace MyChu_WinUI.Features.AcademicExams;

public sealed partial class ExamsPage : Page
{
    private readonly EamsExamFetcher _fetcher = new();
    private CancellationTokenSource? _fetchCts;
    private List<ExamEntry>? _exams;
    private List<ExamSemesterOption> _semesters = [];
    private List<ExamBatchOption> _batches = [];
    private string? _defaultSemesterId;
    private string? _selectedSemester;
    private string? _selectedBatch;
    private string _query = string.Empty;
    private ExamTypeFilter _examType = ExamTypeFilter.All;
    private bool? _arrangedFilter = true;
    private bool _initializing;
    private bool _updatingOptions;
    private int _generation;

    public ExamsPage()
    {
        InitializeComponent();
        _initializing = true;
        ExamTypePicker.ItemsSource = new[] { "全部", "期中", "期末", "其他" };
        ExamTypePicker.SelectedIndex = 0;
        ArrangedPicker.ItemsSource = new[] { "全部", "已安排", "未安排" };
        ArrangedPicker.SelectedIndex = 1;
        _initializing = false;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadCachedThenRefreshAsync();
    }

    private async Task LoadCachedThenRefreshAsync()
    {
        var cache = await ExamCache.LoadAsync();
        if (cache is not null && cache.Semesters.Count > 0)
        {
            _semesters = cache.Semesters;
            _batches = cache.Batches;
            _defaultSemesterId =
                EamsExamFetcher.MatchCurrentSemester(_semesters)
                ?? cache.DefaultSemesterId
                ?? _semesters.FirstOrDefault(option => option.Selected)?.Id
                ?? _semesters[0].Id;
            _selectedSemester = _defaultSemesterId;
            UpdateOptionPickers();
            var cachedExams = await ExamCache.LoadExamsAsync(_selectedSemester, null);
            if (cachedExams is not null)
            {
                _exams = cachedExams;
                StatisticsText.Text = $"共 {_exams.Count} 场考试";
                Render();
            }
        }
        await LoadExamsAsync(loadOptions: true);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _fetchCts?.Cancel();
        base.OnNavigatedFrom(e);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadExamsAsync(loadOptions: true);
    }

    private async Task LoadExamsAsync(bool loadOptions, bool clear = false)
    {
        var requestedSemester = _selectedSemester;
        var requestedBatch = _selectedBatch;
        var generation = ++_generation;
        _fetchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _fetchCts = cts;
        if (clear)
        {
            var cached = await ExamCache.LoadExamsAsync(requestedSemester, requestedBatch);
            if (generation != _generation)
            {
                cts.Dispose();
                return;
            }
            if (cached is not null)
            {
                _exams = cached;
                StatisticsText.Text = $"共 {_exams.Count} 场考试";
                Render();
            }
            else
            {
                _exams = null;
                ContentScroll.Visibility = Visibility.Collapsed;
                EmptyPanel.Visibility = Visibility.Collapsed;
            }
        }
        if (_exams is null)
        {
            StatisticsText.Text = "正在静默读取考试安排…";
        }
        try
        {
            var result = await _fetcher.FetchAsync(
                FetchWebView,
                requestedSemester,
                requestedBatch,
                loadOptions,
                cts.Token);
            if (generation != _generation) return;
            _exams = result.Exams;
            if (loadOptions)
            {
                _semesters = result.Semesters;
                _batches = result.Batches;
                _defaultSemesterId = result.DefaultSemesterId;
                if (string.IsNullOrWhiteSpace(_selectedSemester) ||
                    !_semesters.Any(option => option.Id == _selectedSemester))
                {
                    _selectedSemester = _defaultSemesterId ?? _semesters.FirstOrDefault()?.Id;
                }
                if (_selectedSemester != _defaultSemesterId)
                {
                    _selectedBatch = null;
                }
                UpdateOptionPickers();
            }
            StatisticsText.Text = $"共 {_exams.Count} 场考试";
            Render();
            if (loadOptions)
            {
                await ExamCache.SaveCatalogAsync(_semesters, _batches, _defaultSemesterId);
            }
            await ExamCache.SaveExamsAsync(_selectedSemester, requestedBatch, _exams);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            StatisticsText.Text = "读取失败：" + error.Message;
            if (_exams is null)
            {
                ShowEmpty("考试安排读取失败", error.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(_fetchCts, cts)) _fetchCts = null;
            cts.Dispose();
        }
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _query = QueryBox.Text;
        Render();
    }

    private void ExamTypePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _examType = ExamTypePicker.SelectedIndex switch
        {
            1 => ExamTypeFilter.Midterm,
            2 => ExamTypeFilter.FinalExam,
            3 => ExamTypeFilter.Other,
            _ => ExamTypeFilter.All,
        };
        Render();
    }

    private void ArrangedPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _arrangedFilter = ArrangedPicker.SelectedIndex switch
        {
            1 => true,
            2 => false,
            _ => null,
        };
        Render();
    }

    private async void SemesterPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingOptions || _initializing || _semesters.Count == 0) return;
        if (SemesterPicker.SelectedIndex < 0 || SemesterPicker.SelectedIndex >= _semesters.Count) return;
        var semesterId = _semesters[SemesterPicker.SelectedIndex].Id;
        if (semesterId == _selectedSemester) return;
        _selectedSemester = semesterId;
        _selectedBatch = null;
        UpdateOptionPickers();
        await LoadExamsAsync(loadOptions: false, clear: true);
    }

    private async void BatchPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingOptions || _initializing) return;
        var batchId = BatchPicker.SelectedIndex <= 0
            ? null
            : BatchOptionsForPicker().ElementAtOrDefault(BatchPicker.SelectedIndex - 1)?.Id;
        if (batchId == _selectedBatch) return;
        _selectedBatch = batchId;
        await LoadExamsAsync(loadOptions: false, clear: true);
    }

    private IEnumerable<ExamBatchOption> BatchOptionsForPicker()
    {
        return _batches.Where(option => option.Id != "0");
    }

    private void UpdateOptionPickers()
    {
        _updatingOptions = true;
        try
        {
            SemesterPicker.Visibility = _semesters.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            SemesterPicker.ItemsSource = _semesters.Select(option => option.Label).ToList();
            var semesterIndex = _semesters.FindIndex(option => option.Id == _selectedSemester);
            SemesterPicker.SelectedIndex = semesterIndex >= 0 ? semesterIndex : 0;

            var showBatches = _semesters.Count == 0 || _selectedSemester == _defaultSemesterId;
            var batchOptions = showBatches
                ? BatchOptionsForPicker().ToList()
                : [];
            BatchPicker.Visibility = batchOptions.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            var batchItems = new List<string> { "全部批次" };
            batchItems.AddRange(batchOptions.Select(option => option.Label));
            BatchPicker.ItemsSource = batchItems;
            var batchIndex = _selectedBatch is null
                ? 0
                : batchOptions.FindIndex(option => option.Id == _selectedBatch) + 1;
            BatchPicker.SelectedIndex = Math.Max(0, batchIndex);
        }
        finally
        {
            _updatingOptions = false;
        }
    }

    private void Render()
    {
        if (_exams is null) return;
        ContentScroll.Visibility = Visibility.Visible;
        EmptyPanel.Visibility = Visibility.Collapsed;
        SectionsHost.Children.Clear();

        if (_exams.Count == 0)
        {
            CountText.Text = "0 场考试";
            SectionsHost.Children.Add(CreateEmptyCard("本学期暂无考试安排"));
            return;
        }

        var visible = ComputeVisible(_exams);
        var totalVisible = visible.Active.Count + visible.Completed.Count;
        CountText.Text = $"{totalVisible} 场考试";

        if (totalVisible == 0)
        {
            SectionsHost.Children.Add(CreateEmptyCard("没有符合筛选条件的考试"));
            return;
        }

        foreach (var item in visible.Active)
        {
            SectionsHost.Children.Add(CreateExamCard(item));
        }
        if (visible.Completed.Count > 0)
        {
            SectionsHost.Children.Add(new TextBlock
            {
                Text = "已结束",
                FontSize = 12,
                Opacity = 0.65,
                Margin = new Thickness(0, 8, 0, 0),
            });
            foreach (var exam in visible.Completed)
            {
                SectionsHost.Children.Add(CreateExamCard(
                    new ExamViewItem(exam, ExamUrgency.Completed, null)));
            }
        }
    }

    private (List<ExamViewItem> Active, List<ExamEntry> Completed) ComputeVisible(List<ExamEntry> source)
    {
        var keyword = _query.Trim().ToLowerInvariant();
        var now = DateTime.Now;
        var cutoff = now.AddDays(7);
        var today = now.Date;
        var scheduled = new List<(ExamEntry Exam, DateTime Start, bool Ongoing, int Index)>();
        var undated = new List<ExamViewItem>();
        var completed = new List<ExamEntry>();

        for (var index = 0; index < source.Count; index++)
        {
            var exam = source[index];
            if (!MatchesType(exam) ||
                (_arrangedFilter is not null && exam.IsScheduled != _arrangedFilter) ||
                (keyword.Length > 0 &&
                 !exam.CourseName.ToLowerInvariant().Contains(keyword, StringComparison.Ordinal) &&
                 !exam.CourseSequence.ToLowerInvariant().Contains(keyword, StringComparison.Ordinal)))
            {
                continue;
            }

            var explicitStart = ExamTime.Start(exam, requireExplicitTime: true);
            var start = explicitStart ?? ExamTime.Start(exam);
            if (start is null)
            {
                undated.Add(new ExamViewItem(exam, ExamUrgency.Upcoming, null));
                continue;
            }

            var end = ExamTime.End(exam, start.Value);
            if (end <= now)
            {
                completed.Add(exam);
                continue;
            }

            var ongoing = explicitStart is not null && start.Value <= now;
            scheduled.Add((exam, start.Value, ongoing, index));
        }

        scheduled.Sort((left, right) =>
        {
            var byStart = left.Start.CompareTo(right.Start);
            return byStart == 0 ? left.Index.CompareTo(right.Index) : byStart;
        });

        var active = new List<ExamViewItem>();
        foreach (var item in scheduled)
        {
            if (item.Ongoing)
            {
                active.Add(new ExamViewItem(item.Exam, ExamUrgency.Ongoing, "进行中"));
            }
            else if (item.Start <= cutoff)
            {
                var startDate = item.Start.Date;
                var days = (startDate - today).Days;
                var label = days <= 0 ? "今天" : days == 1 ? "明天" : $"{days}天后";
                active.Add(new ExamViewItem(item.Exam, ExamUrgency.WithinWeek, label));
            }
            else
            {
                active.Add(new ExamViewItem(item.Exam, ExamUrgency.Upcoming, null));
            }
        }
        active.AddRange(undated);
        return (active, completed);
    }

    private bool MatchesType(ExamEntry exam)
    {
        return _examType switch
        {
            ExamTypeFilter.All => true,
            ExamTypeFilter.Midterm => exam.ExamType.Contains("期中", StringComparison.Ordinal),
            ExamTypeFilter.FinalExam => exam.ExamType.Contains("期末", StringComparison.Ordinal),
            ExamTypeFilter.Other =>
                !string.IsNullOrWhiteSpace(exam.ExamType) &&
                !exam.ExamType.Contains("期中", StringComparison.Ordinal) &&
                !exam.ExamType.Contains("期末", StringComparison.Ordinal),
            _ => true,
        };
    }

    private FrameworkElement CreateExamCard(ExamViewItem item)
    {
        var exam = item.Exam;
        var stack = new StackPanel { Spacing = 5 };

        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleGrid.Children.Add(new TextBlock
        {
            Text = exam.DisplayName,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrWhiteSpace(item.BadgeLabel))
        {
            var badge = CreateBadge(item.BadgeLabel);
            Grid.SetColumn(badge, 1);
            titleGrid.Children.Add(badge);
        }
        stack.Children.Add(titleGrid);

        var dateTime = Join(exam.ExamDate, exam.Arrangement);
        if (!string.IsNullOrWhiteSpace(dateTime))
        {
            stack.Children.Add(CreateIconLine("\uE823", dateTime));
        }
        var location = exam.Location.Trim();
        var seat = exam.Seat.Trim();
        var locationLine = Join(location, string.IsNullOrWhiteSpace(seat) ? string.Empty : $"座位 {seat}");
        if (!string.IsNullOrWhiteSpace(locationLine))
        {
            stack.Children.Add(CreateLocationLine(locationLine, location));
        }

        var rawStatus = exam.Status.Trim();
        var status = rawStatus == "正常" ? string.Empty : rawStatus;
        var meta = Join(exam.ExamType, status);
        if (!string.IsNullOrWhiteSpace(meta))
        {
            stack.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 12,
                Opacity = 0.65,
            });
        }
        if (!string.IsNullOrWhiteSpace(exam.Note))
        {
            stack.Children.Add(new TextBlock
            {
                Text = exam.Note,
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        return new Border
        {
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 12, 16, 12),
            Opacity = item.Urgency == ExamUrgency.Completed ? 0.65 : 1,
            Child = stack,
        };
    }

    private FrameworkElement CreateBadge(string label)
    {
        return new Border
        {
            Background = ThemeBrush("AccentFillColorDefaultBrush"),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = label,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("TextOnAccentFillColorPrimaryBrush"),
            },
        };
    }

    private static FrameworkElement CreateIconLine(string glyph, string text)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
        };
        row.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = 14,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }

    private FrameworkElement CreateLocationLine(string text, string rawLocation)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(CreateIconLine("\uE707", text));
        if (!string.IsNullOrWhiteSpace(rawLocation))
        {
            var mapButton = new Button
            {
                Padding = new Thickness(6, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Content = new FontIcon { Glyph = "\uE81D", FontSize = 13 },
            };
            ToolTipService.SetToolTip(mapButton, "在地图中查看");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(mapButton, "在地图中查看");
            var location = rawLocation.Trim();
            mapButton.Click += (_, _) =>
                Frame.Navigate(typeof(MyChu_WinUI.Features.CampusMap.MapPage), location);
            Grid.SetColumn(mapButton, 1);
            grid.Children.Add(mapButton);
        }
        return grid;
    }

    private FrameworkElement CreateEmptyCard(string text)
    {
        return new Border
        {
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = new TextBlock
            {
                Text = text,
                Opacity = 0.65,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
    }

    private static string Join(string left, string right)
    {
        var a = left.Trim();
        var b = right.Trim();
        if (a.Length == 0) return b;
        if (b.Length == 0) return a;
        return a + " · " + b;
    }

    private void ShowEmpty(string title, string detail)
    {
        ContentScroll.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Visible;
        EmptyTitleText.Text = title;
        EmptyDetailText.Text = detail;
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

internal enum ExamTypeFilter
{
    All,
    Midterm,
    FinalExam,
    Other,
}
