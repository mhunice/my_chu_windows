using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Features.Wozaichangda;
using MyChu_WinUI.Pages;

namespace MyChu_WinUI.Features.Zhihuishu;

public sealed partial class ZhihuishuPage : Page
{
    private readonly ZhihuishuSession _session = ZhihuishuSession.Instance;
    private ZhihuishuSection _section = ZhihuishuSection.Courses;
    private ZhihuishuSectionPageData? _data;
    private ZhihuishuException? _error;
    private bool _todoOnly = true;
    private bool _loading;
    private int _generation;

    public ZhihuishuPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        SectionPicker.SelectedIndex = 0;
        _ = LoadAsync(force: false);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _generation++;
        base.OnNavigatedFrom(e);
    }

    private void SectionPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionPicker.SelectedIndex < 0) return;
        var next = (ZhihuishuSection)SectionPicker.SelectedIndex;
        if (next == _section) return;
        _section = next;
        _data = null;
        _error = null;
        FilterHost.Visibility = _section == ZhihuishuSection.Courses ? Visibility.Collapsed : Visibility.Visible;
        _ = LoadAsync(force: false);
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (TodoOnlyButton is null) return;
        var nextTodo = TodoOnlyButton.IsChecked == true;
        if (nextTodo == _todoOnly && _data is not null) return;
        _todoOnly = nextTodo;
        if (_data is not null) Render();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        await LoadAsync(force: true);
    }

    private async Task LoadAsync(bool force)
    {
        if (_loading) return;
        _loading = true;
        var generation = ++_generation;
        if (_data is null)
        {
            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
            EmptyPanel.Visibility = Visibility.Collapsed;
            ItemsHost.Children.Clear();
            CountText.Text = string.Empty;
        }
        StatusText.Text = "正在加载智慧树…";
        ZhihuishuSectionResult result;
        try
        {
            if (!_session.IsSignedIn)
            {
                StatusText.Text = "正在通过统一身份登录智慧树…";
                await _session.LoginWithWebViewAsync(LoginWebView);
            }
            result = await _session.LoadSectionAsync(_section, force);
            if (result.Error?.Kind == ZhihuishuFailure.Authentication)
            {
                StatusText.Text = "智慧树登录态已失效，正在重新登录…";
                await _session.LoginWithWebViewAsync(LoginWebView);
                result = await _session.LoadSectionAsync(_section, force);
            }
        }
        catch (ZhihuishuException error)
        {
            result = new ZhihuishuSectionResult(null, false, error);
        }
        catch (Exception error)
        {
            result = new ZhihuishuSectionResult(null, false,
                new ZhihuishuException(ZhihuishuFailure.Unavailable, error.Message));
        }
        _loading = false;
        if (generation != _generation) return;
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        if (result.Data is not null) _data = result.Data;
        _error = result.Error;
        if (_data is null && _error is not null) _data = null;
        Render();
    }

    private void Render()
    {
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        UpdateBanner();
        ItemsHost.Children.Clear();
        var data = _data;
        if (data is null)
        {
            EmptyPanel.Visibility = Visibility.Visible;
            CountText.Text = string.Empty;
            EmptyActionButton.Visibility = _error?.Kind == ZhihuishuFailure.UnboundAccount
                ? Visibility.Visible
                : Visibility.Collapsed;
            EmptyText.Text = _error?.Message ?? "智慧树加载失败";
            StatusText.Text = _error?.Message ?? "智慧树加载失败";
            return;
        }
        EmptyPanel.Visibility = Visibility.Collapsed;
        StatusText.Text = data.Warnings.Count > 0
            ? "部分内容暂不可用：" + string.Join("、", data.Warnings)
            : "查看智慧树课程、作业与考试。";
        if (_section == ZhihuishuSection.Courses)
        {
            CountText.Text = data.Courses.Count > 0 ? $"共 {data.Courses.Count} 门课程" : string.Empty;
            foreach (var course in data.Courses) ItemsHost.Children.Add(CreateCourseCard(course));
            if (data.Courses.Count == 0) ShowEmpty("暂无智慧树课程");
            return;
        }
        var tasks = data.Tasks;
        var visible = _todoOnly
            ? tasks.Where(t => t.NeedsAction || t.Status == ZhihuishuTaskStatus.NeedsCheck).ToList()
            : tasks.ToList();
        CountText.Text = visible.Count > 0 ? $"共 {visible.Count} 条" : string.Empty;
        foreach (var task in visible) ItemsHost.Children.Add(CreateTaskCard(task));
        if (visible.Count == 0)
        {
            var kind = _section == ZhihuishuSection.Assignments ? "作业" : "考试";
            ShowEmpty(_todoOnly && tasks.Count > 0 ? $"暂无待办{kind}" : $"暂无智慧树{kind}");
        }
    }

    private void ShowEmpty(string message)
    {
        EmptyPanel.Visibility = Visibility.Visible;
        EmptyText.Text = message;
        EmptyActionButton.Visibility = Visibility.Collapsed;
    }

    private void UpdateBanner()
    {
        if (_error is null && (_data is null || _data.Warnings.Count == 0))
        {
            BannerBorder.Visibility = Visibility.Collapsed;
            return;
        }
        var parts = new List<string>();
        if (_error is not null) parts.Add(_error.Message);
        if (_data is not null) parts.AddRange(_data.Warnings);
        BannerText.Text = string.Join("；", parts);
        BannerBorder.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BannerActionButton.Visibility = _error is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement CreateCourseCard(ZhihuishuCourseItem course)
    {
        var stack = new StackPanel { Spacing = 4 };
        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = course.Name,
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var kindLabel = course.Kind switch
        {
            ZhihuishuCourseKind.Smart => "智慧课程",
            ZhihuishuCourseKind.Shared => "共享课",
            _ => "翻转课",
        };
        var badge = CreateBadge(kindLabel, false);
        Grid.SetColumn(badge, 1);
        titleRow.Children.Add(badge);
        stack.Children.Add(titleRow);
        var parts = new List<string>();
        if (course.ClassName.Length > 0) parts.Add(course.ClassName);
        if (course.TeacherName.Length > 0) parts.Add(course.TeacherName);
        if (course.ProgressPercent is not null) parts.Add(course.ProgressPercent + "%");
        if (course.TermOrStatusLabel.Length > 0) parts.Add(course.TermOrStatusLabel);
        if (parts.Count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", parts),
                FontSize = 12,
                Opacity = 0.65,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        var button = WrapCard(stack);
        AutomationProperties.SetName(button, course.Name);
        button.Click += async (_, _) => await OpenWebAsync(course.Name,
            course.EffectiveUri ?? ZhihuishuEndpoints.OnlineWebHomeUri);
        return button;
    }

    private FrameworkElement CreateTaskCard(ZhihuishuTaskItem task)
    {
        var stack = new StackPanel { Spacing = 4 };
        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = task.Title,
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (task.RawStatusLabel.Length > 0)
        {
            var badge = CreateBadge(task.RawStatusLabel, task.NeedsAction);
            Grid.SetColumn(badge, 1);
            titleRow.Children.Add(badge);
        }
        stack.Children.Add(titleRow);
        var subParts = new List<string>();
        if (task.CourseName.Length > 0) subParts.Add(task.CourseName);
        if (task.KindLabel.Length > 0) subParts.Add(task.KindLabel);
        if (task.ChapterLabel.Length > 0) subParts.Add(task.ChapterLabel);
        if (subParts.Count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", subParts),
                FontSize = 12,
                Opacity = 0.65,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        var metaParts = new List<string>();
        if (task.DueAt is { } due) metaParts.Add(FormatTime(due) + " 截止");
        if (task.Score is not null && task.TotalScore is not null) metaParts.Add($"{task.Score}/{task.TotalScore} 分");
        else if (task.Score is not null) metaParts.Add(task.Score + " 分");
        else if (task.TotalScore is not null) metaParts.Add("满分 " + task.TotalScore + " 分");
        if (task.RoomAddress.Length > 0) metaParts.Add(task.RoomAddress);
        if (metaParts.Count > 0)
        {
            stack.Children.Add(new TextBlock { Text = string.Join(" · ", metaParts), FontSize = 12, Opacity = 0.65 });
        }
        var button = WrapCard(stack);
        AutomationProperties.SetName(button, task.Title);
        button.Click += async (_, _) => await OpenTaskAsync(task);
        return button;
    }

    private static Button WrapCard(FrameworkElement content)
    {
        return new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 10, 14, 10),
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
    }

    private static Border CreateBadge(string label, bool highlighted)
    {
        return new Border
        {
            Background = Application.Current.Resources[
                highlighted ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8, 0, 0, 0),
            Child = new TextBlock
            {
                Text = label,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Application.Current.Resources[
                    highlighted ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush"] as Microsoft.UI.Xaml.Media.Brush,
            },
        };
    }

    private static async Task<string> FormatTimeStatic(DateTimeOffset value)
    {
        await Task.CompletedTask;
        return FormatTime(value);
    }

    private static string FormatTime(DateTimeOffset value)
    {
        var east8 = value.ToUniversalTime().ToOffset(TimeSpan.FromHours(8));
        return east8.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private async Task OpenWebAsync(string title, Uri uri)
    {
        if (Frame is not null)
        {
            Frame.Navigate(typeof(WebPage), new WebTarget(title, uri.ToString()));
            return;
        }
        await Task.CompletedTask;
    }

    private async Task OpenTaskAsync(ZhihuishuTaskItem task)
    {
        if (!task.IsExam && task.SupportsNativeDetail)
        {
            await ShowHomeworkDetailAsync(task);
            return;
        }
        await ShowTaskDetailAsync(task);
    }

    private async Task ShowTaskDetailAsync(ZhihuishuTaskItem task)
    {
        var panel = new StackPanel { Spacing = 6, MinWidth = 360 };
        void AddRow(string label, string value)
        {
            if (value.Length == 0) return;
            panel.Children.Add(new TextBlock { Text = label + "：" + value, TextWrapping = TextWrapping.Wrap });
        }
        AddRow("课程", task.CourseName);
        AddRow("类型", task.KindLabel);
        AddRow("状态", task.RawStatusLabel);
        if (task.StartAt is { } start) AddRow("开始", FormatTime(start));
        if (task.DueAt is { } due) AddRow("截止", FormatTime(due));
        if (task.LatestSubmitAt is { } latest) AddRow("补交截止", FormatTime(latest));
        if (task.PeerReviewEndAt is { } peer) AddRow("互评截止", FormatTime(peer));
        if (task.ProblemNum is > 0) AddRow("题数", task.ProblemNum + " 题");
        if (task.LimitMinutes is > 0) AddRow("限时", task.LimitMinutes + " 分钟");
        if (task.RemainCount is not null) AddRow("剩余次数", task.RemainCount + " 次");
        if (task.Score is not null || task.TotalScore is not null)
            AddRow("分数", task.Score is not null && task.TotalScore is not null
                ? $"{task.Score}/{task.TotalScore}"
                : task.Score ?? "满分 " + task.TotalScore);
        AddRow("地点", task.RoomAddress);
        AddRow("教师", task.TeacherName);
        if (task.IsExam && task.EffectiveUri is null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "考试需从智慧树课程考试页核验后进入，请打开智慧树网页版查看。",
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = task.Title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
            CloseButtonText = "关闭",
        };
        if (task.EffectiveUri is not null)
        {
            var openButton = new Button { Content = "在智慧树打开" };
            var uri = task.EffectiveUri;
            openButton.Click += (_, _) =>
            {
                dialog.Hide();
                Frame.Navigate(typeof(WebPage), new WebTarget(task.Title, uri.ToString()));
            };
            panel.Children.Add(openButton);
        }
        await dialog.ShowAsync();
    }

    private async Task ShowHomeworkDetailAsync(ZhihuishuTaskItem task)
    {
        var stack = new StackPanel { Spacing = 6, MinWidth = 460 };
        stack.Children.Add(new TextBlock { Text = task.Title, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var body = new TextBlock { Text = "正在加载…", TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(body);
        var attachments = new StackPanel { Spacing = 4 };
        stack.Children.Add(attachments);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "作业详情",
            Content = new ScrollViewer { Content = stack, MaxHeight = 560 },
            CloseButtonText = "关闭",
        };
        _ = LoadDetailAsync();
        await dialog.ShowAsync();

        async Task LoadDetailAsync()
        {
            try
            {
                var detail = await _session.LoadHomeworkDetailAsync(task);
                body.Text = detail.RequirementText.Length > 0 ? detail.RequirementText : "暂无作业要求。";
                foreach (var attachment in detail.TeacherAttachments.Concat(detail.StudentAttachments))
                {
                    var target = attachment;
                    var button = new Button
                    {
                        Content = (target.IsStudentSubmission ? "提交 · " : "附件 · ") + target.Title,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                    };
                    AutomationProperties.SetName(button, target.Title);
                    button.Click += (_, _) =>
                    {
                        dialog.Hide();
                        Frame.Navigate(typeof(WebPage), new WebTarget(target.Title, target.Url.ToString()));
                    };
                    attachments.Children.Add(button);
                }
                if (detail.Questions.Count > 0)
                {
                    stack.Children.Add(new TextBlock { Text = "题目", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    foreach (var question in detail.Questions)
                    {
                        stack.Children.Add(new TextBlock
                        {
                            Text = $"{question.GroupTitle} · {question.QuestionType}：{question.StemText}",
                            TextWrapping = TextWrapping.Wrap,
                        });
                    }
                }
            }
            catch (ZhihuishuException error)
            {
                body.Text = error.Message;
            }
            catch (Exception error)
            {
                body.Text = "作业详情加载失败：" + error.Message;
            }
        }
    }

    private void WebButton_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(WebPage), new WebTarget("智慧树", ZhihuishuEndpoints.OnlineWebHomeUri.ToString()));
    }

    private async void BannerActionButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadAsync(force: true);
    }
}
