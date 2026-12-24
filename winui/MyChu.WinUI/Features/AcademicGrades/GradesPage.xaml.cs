using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Controls;
using Windows.UI;

namespace MyChu_WinUI.Features.AcademicGrades;

public sealed partial class GradesPage : Page
{
    private readonly EamsGradeFetcher _fetcher = new();
    private CancellationTokenSource? _fetchCts;
    private GradeReport? _report;
    private List<string> _terms = [];
    private string? _selectedTerm;
    private bool _termInitialized;
    private bool _updatingTerm;
    private bool _fetching;

    public GradesPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadCachedThenFetchAsync();
    }

    private async Task LoadCachedThenFetchAsync()
    {
        var cached = await GradeCache.LoadAsync();
        if (cached?.Report is { } report)
        {
            _report = report;
            Render(report);
            if (DateTimeOffset.UtcNow - cached.FetchedAt <= GradeCache.FreshFor)
            {
                StatisticsText.Text = "缓存 · " + StatisticsText.Text;
                return;
            }
        }
        await StartFetchAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _fetchCts?.Cancel();
        base.OnNavigatedFrom(e);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await StartFetchAsync();
    }

    private async Task StartFetchAsync()
    {
        if (_fetching) return;
        _fetching = true;
        StatisticsText.Text = "正在静默读取成绩…";

        var cts = new CancellationTokenSource();
        _fetchCts = cts;
        try
        {
            var report = await _fetcher.FetchAsync(FetchWebView, cts.Token);
            _report = report;
            await GradeCache.SaveAsync(report);
            Render(report);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            StatisticsText.Text = "读取失败：" + error.Message;
            if (_report is null)
            {
                ShowEmpty("成绩读取失败", error.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(_fetchCts, cts)) _fetchCts = null;
            cts.Dispose();
            _fetching = false;
        }
    }

    private void TermPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingTerm || _report is null) return;
        var index = TermPicker.SelectedIndex;
        _selectedTerm = index <= 0 || index - 1 >= _terms.Count
            ? null
            : _terms[index - 1];
        _termInitialized = true;
        RenderSections();
    }

    private void Render(GradeReport report)
    {
        ContentScroll.Visibility = Visibility.Visible;
        EmptyPanel.Visibility = Visibility.Collapsed;

        if (report.EnrollmentSummary is { } enrollment)
        {
            EnrollmentCard.Visibility = Visibility.Visible;
            AverageGpaText.Text = AcademicValue(enrollment.AverageGpa);
            CreditsText.Text = AcademicValue(enrollment.TotalCredits);
            CourseCountText.Text = AcademicValue(enrollment.CourseCount);
        }
        else
        {
            EnrollmentCard.Visibility = Visibility.Collapsed;
        }

        StatisticsText.Text = string.IsNullOrWhiteSpace(report.StatisticsAt)
            ? $"共 {report.MajorGrades.Count} 门主修课程"
            : $"数据统计时间 {report.StatisticsAt}";

        _terms = report.MajorGrades
            .Select(grade => grade.Term)
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(term => term, StringComparer.Ordinal)
            .ToList();
        TermOverviewCard.Visibility = _terms.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (!_termInitialized && _terms.Count > 0)
        {
            _selectedTerm = _terms[0];
            _termInitialized = true;
        }
        else if (_selectedTerm is not null && !_terms.Contains(_selectedTerm))
        {
            _selectedTerm = _terms.Count > 0 ? _terms[0] : null;
        }

        var items = new List<string> { "全部学期" };
        items.AddRange(_terms);
        _updatingTerm = true;
        try
        {
            TermPicker.ItemsSource = items;
            TermPicker.SelectedIndex = _selectedTerm is null
                ? 0
                : Math.Max(0, _terms.IndexOf(_selectedTerm) + 1);
        }
        finally
        {
            _updatingTerm = false;
        }

        RenderSections();
    }

    private void RenderSections()
    {
        SectionsHost.Children.Clear();
        if (_report is null)
        {
            ShowEmpty("暂无成绩数据", "成绩页会复用统一身份会话，不需要再次登录。");
            return;
        }

        var report = _report;
        var visibleMajor = report.MajorGrades
            .Where(grade => _selectedTerm is null || grade.Term == _selectedTerm)
            .ToList();
        var visibleMinor = report.MinorGrades
            .Where(grade => _selectedTerm is null || grade.Term == _selectedTerm)
            .ToList();
        var selectedSummary = _selectedTerm is null
            ? null
            : FindTermSummary(report, _selectedTerm);
        var selectedWeighted = _selectedTerm is null
            ? null
            : report.WeightedGpaForTerm(_selectedTerm);

        var hasTermSummary = selectedSummary is not null || selectedWeighted is not null;
        TermOverviewSummary.Visibility = _selectedTerm is not null && hasTermSummary
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (_selectedTerm is not null && hasTermSummary)
        {
            TermAverageGpaText.Text = AcademicValue(selectedSummary?.AverageGpa);
            TermWeightedGpaText.Text = AcademicValue(selectedWeighted);
            TermCreditsText.Text = AcademicValue(selectedSummary?.TotalCredits);
        }

        SectionsHost.Children.Add(CreateSectionHeader("主修成绩", visibleMajor.Count));
        if (visibleMajor.Count == 0)
        {
            SectionsHost.Children.Add(CreateEmptyCard(
                _selectedTerm is null ? "暂无成绩" : "该学期暂无成绩"));
        }
        else if (_selectedTerm is null)
        {
            var groups = visibleMajor
                .GroupBy(grade => string.IsNullOrWhiteSpace(grade.Term) ? "未分学期" : grade.Term)
                .OrderByDescending(group => group.Key, StringComparer.Ordinal)
                .ToList();
            foreach (var group in groups)
            {
                var summary = FindTermSummary(report, group.Key);
                var weighted = report.WeightedGpaForTerm(group.Key);
                SectionsHost.Children.Add(CreateTermSummaryCard(
                    group.Key, summary, weighted, group.Count(), showCourseCount: true));
                SectionsHost.Children.Add(CreateGradeList(group.ToList()));
            }
        }
        else
        {
            SectionsHost.Children.Add(CreateGradeList(visibleMajor));
        }

        if (visibleMinor.Count > 0)
        {
            SectionsHost.Children.Add(CreateSectionHeader("辅修成绩", visibleMinor.Count));
            SectionsHost.Children.Add(CreateGradeList(visibleMinor));
        }

        StatisticsFooterText.Visibility = string.IsNullOrWhiteSpace(report.StatisticsAt)
            ? Visibility.Collapsed
            : Visibility.Visible;
        StatisticsFooterText.Text = string.IsNullOrWhiteSpace(report.StatisticsAt)
            ? string.Empty
            : $"数据统计时间：{report.StatisticsAt}";
    }

    private FrameworkElement CreateSectionHeader(string title, int count)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
        });
        var countText = new TextBlock
        {
            Text = $"{count} 门",
            FontSize = 12,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(countText, 1);
        grid.Children.Add(countText);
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

    private FrameworkElement CreateTermSummaryCard(
        string term,
        GradeTermSummary? summary,
        string? weightedGpa,
        int courseCount,
        bool showCourseCount)
    {
        var stack = new StackPanel { Spacing = 10 };
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = summary?.Label ?? term,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
        });
        if (showCourseCount)
        {
            var count = new TextBlock
            {
                Text = $"{courseCount} 门",
                FontSize = 12,
                Opacity = 0.65,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(count, 1);
            header.Children.Add(count);
        }
        stack.Children.Add(header);

        if (summary is not null || weightedGpa is not null)
        {
            var metrics = new Grid { ColumnSpacing = 8 };
            metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metrics.Children.Add(CreateMetric("平均绩点", AcademicValue(summary?.AverageGpa), true));
            var weighted = CreateMetric("加权绩点", AcademicValue(weightedGpa), true);
            Grid.SetColumn(weighted, 1);
            metrics.Children.Add(weighted);
            var credits = CreateMetric("学分", AcademicValue(summary?.TotalCredits), false);
            Grid.SetColumn(credits, 2);
            metrics.Children.Add(credits);
            stack.Children.Add(metrics);
        }

        return new Border
        {
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 14, 16, 14),
            Child = stack,
        };
    }

    private static FrameworkElement CreateMetric(string label, string value, bool prominent)
    {
        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 2,
        };
        stack.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = prominent ? 20 : 16,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Opacity = 0.65,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        return stack;
    }

    private FrameworkElement CreateGradeList(List<CourseGrade> grades)
    {
        var panel = new AdaptiveCardPanel
        {
            MinItemWidth = 420,
            ColumnSpacing = 0,
            RowSpacing = 0,
        };
        foreach (var grade in grades) panel.Children.Add(CreateGradeRow(grade));
        return new Border
        {
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = panel,
        };
    }

    private FrameworkElement CreateGradeRow(CourseGrade grade)
    {
        var grid = new Grid
        {
            ColumnSpacing = 12,
            Padding = new Thickness(16, 12, 16, 12),
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });

        grid.Children.Add(CreateScoreBadge(grade.FinalScoreDisplay));

        var details = new StackPanel { Spacing = 3 };        details.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(grade.CourseName) ? "未命名课程" : grade.CourseName,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var metadata = string.Join(" · ", new[]
        {
            grade.CourseCode,
            string.IsNullOrWhiteSpace(grade.Credit) ? string.Empty : $"{grade.Credit} 学分",
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
        if (!string.IsNullOrWhiteSpace(metadata))
        {
            details.Children.Add(new TextBlock
            {
                Text = metadata,
                FontSize = 12,
                Opacity = 0.65,
            });
        }
        if (!string.IsNullOrWhiteSpace(grade.Category))
        {
            var categoryRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
            };
            categoryRow.Children.Add(new TextBlock
            {
                Text = grade.Category,
                FontSize = 12,
                Opacity = 0.65,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (AcademicWeightedGpaCalculator.IsExcludedCategory(grade.Category))
            {
                categoryRow.Children.Add(CreateExcludedTag());
            }
            details.Children.Add(categoryRow);
        }
        Grid.SetColumn(details, 1);
        grid.Children.Add(details);

        var gpaColumn = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 1,
        };
        gpaColumn.Children.Add(new TextBlock
        {
            Text = grade.GradePointDisplay,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        gpaColumn.Children.Add(new TextBlock
        {
            Text = "绩点",
            FontSize = 11,
            Opacity = 0.65,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        Grid.SetColumn(gpaColumn, 2);
        grid.Children.Add(gpaColumn);

        var chevron = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 14,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(chevron, 3);
        grid.Children.Add(chevron);

        var row = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
        row.Children.Add(grid);
        row.Tapped += async (_, _) => await ShowGradeDetailsAsync(grade);
        return row;
    }

    private FrameworkElement CreateScoreBadge(string score)
    {
        var parsed = double.TryParse(
            score,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : (double?)null;
        var dark = ActualTheme == ElementTheme.Dark;
        var (background, foreground) = parsed switch
        {
            null => dark
                ? (Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), Color.FromArgb(0xFF, 0xC0, 0xC0, 0xC0))
                : (Color.FromArgb(0x12, 0x00, 0x00, 0x00), Color.FromArgb(0xFF, 0x5F, 0x5F, 0x5F)),
            >= 90 => dark
                ? (Color.FromArgb(0x33, 0x22, 0xC5, 0x5E), Color.FromArgb(0xFF, 0x6E, 0xE7, 0xA0))
                : (Color.FromArgb(0xFF, 0xDC, 0xFC, 0xE7), Color.FromArgb(0xFF, 0x16, 0x65, 0x34)),
            >= 80 => dark
                ? (Color.FromArgb(0x33, 0x3B, 0x82, 0xF6), Color.FromArgb(0xFF, 0x8C, 0xB8, 0xFF))
                : (Color.FromArgb(0xFF, 0xDB, 0xEA, 0xFE), Color.FromArgb(0xFF, 0x1D, 0x4E, 0xD8)),
            >= 60 => dark
                ? (Color.FromArgb(0x33, 0xF0, 0xB4, 0x29), Color.FromArgb(0xFF, 0xF6, 0xC8, 0x5A))
                : (Color.FromArgb(0xFF, 0xFE, 0xF3, 0xC7), Color.FromArgb(0xFF, 0x92, 0x40, 0x0E)),
            _ => dark
                ? (Color.FromArgb(0x33, 0xE5, 0x48, 0x4D), Color.FromArgb(0xFF, 0xFF, 0x7B, 0x7F))
                : (Color.FromArgb(0xFF, 0xFE, 0xE2, 0xE2), Color.FromArgb(0xFF, 0xB9, 0x1C, 0x1C)),
        };
        return new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(background),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = score,
                Foreground = new SolidColorBrush(foreground),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private FrameworkElement CreateExcludedTag()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        return new Border
        {
            Background = new SolidColorBrush(dark
                ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x12, 0x00, 0x00, 0x00)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "不计入加权",
                FontSize = 10,
                Opacity = 0.75,
            },
        };
    }

    private static string AcademicValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static GradeTermSummary? FindTermSummary(GradeReport report, string term)
    {
        return report.TermSummaries.FirstOrDefault(summary =>
            $"{summary.AcademicYear} {summary.Semester}".Trim() == term);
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

    private void ShowEmpty(string title, string detail)
    {
        ContentScroll.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Visible;
        EmptyTitleText.Text = title;
        EmptyDetailText.Text = detail;
    }

    private async Task ShowGradeDetailsAsync(CourseGrade grade)
    {
        if (XamlRoot is null) return;
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(grade.CourseName) ? "未命名课程" : grade.CourseName,
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
        });

        var summary = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
        };
        summary.Children.Add(CreateChip($"总评 {grade.FinalScoreDisplay}"));
        summary.Children.Add(CreateChip($"绩点 {grade.GradePointDisplay}"));
        if (!string.IsNullOrWhiteSpace(grade.Credit))
        {
            summary.Children.Add(CreateChip($"学分 {grade.Credit}"));
        }
        content.Children.Add(summary);
        if (AcademicWeightedGpaCalculator.IsExcludedCategory(grade.Category))
        {
            content.Children.Add(CreateExcludedTag());
        }

        var courseItems = new List<(string Label, string Value)>
        {
            ("课程代码", grade.CourseCode),
            ("课程序号", grade.CourseSequence),
            ("课程类别", grade.Category),
            ("学分", grade.Credit),
            ("教师", grade.Teacher),
            ("记分制", grade.ScoreSystem),
            ("备注", grade.Note),
        };
        var scoreItems = new List<(string Label, string Value)>
        {
            ("期中", grade.MidtermScore),
            ("期末", grade.FinalExamScore),
            ("平时", grade.UsualScore),
            ("总评", grade.TotalScore),
            ("实验", grade.LabScore),
            ("最终", grade.FinalScore),
            ("绩点", grade.GradePoint),
            ("补考", grade.MakeupScore),
            ("重修", grade.RetakeStatus),
        };
        AddDetailSection(content, "课程信息", courseItems);
        AddDetailSection(content, "成绩明细", scoreItems);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "课程成绩",
            Content = new ScrollViewer { Content = content, MaxHeight = 600 },
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
    }

    private FrameworkElement CreateChip(string text)
    {
        return new Border
        {
            Background = ThemeBrush("CardBackgroundFillColorSecondaryBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 3, 8, 3),
            Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold },
        };
    }

    private static void AddDetailSection(
        StackPanel panel,
        string title,
        List<(string Label, string Value)> items)
    {
        var visible = items.Where(item => !string.IsNullOrWhiteSpace(item.Value)).ToList();
        if (visible.Count == 0) return;
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 8, 0, 0),
        });
        foreach (var item in visible)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"{item.Label}：{item.Value}",
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }
}
