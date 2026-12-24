using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace MyChu_WinUI.Features.TronclassPortal;

public sealed partial class TronclassPortalPage : Page
{
    private readonly TronclassPortalService _service = new();
    private List<TronclassCourse> _courses = [];
    private TronclassCourse? _selectedCourse;
    private List<TronclassFile> _files = [];
    private string? _cookie;
    private CancellationTokenSource? _cts;
    private bool _loading;

    public TronclassPortalPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadCoursesAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _cts?.Cancel();
        base.OnNavigatedFrom(e);
    }

    private async Task LoadCoursesAsync()
    {
        if (_loading) return;
        _loading = true;
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        StatusText.Text = "正在读取课程列表…";
        try
        {
            _cookie = await _service.EnsureSessionAsync(SessionWebView, cts.Token);
            var courseError = (string?)null;
            try { _courses = await _service.FetchCoursesAsync(SessionWebView, cts.Token); }
            catch (Exception courseError2) { courseError = courseError2.Message; }
            var todos = await _service.FetchTodosAsync(SessionWebView, cts.Token);
            _selectedCourse = null;
            BackButton.Visibility = Visibility.Collapsed;
            RenderCourses();
            StatusText.Text = _courses.Count == 0
                ? $"课程列表为空（{courseError}）；待办接口返回 {todos.Count} 条。"
                : $"共 {_courses.Count} 门课程，{todos.Count} 条待办。";
        }
        catch (Exception error) { StatusText.Text = error.Message; }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _cts = null;
            cts.Dispose();
            _loading = false;
        }
    }

    private void RenderCourses()
    {
        ContentHost.Children.Clear();
        foreach (var course in _courses)
        {
            var card = CreateCard(course.Name, course.Instructors);
            card.Tapped += async (_, _) =>
            {
                if (_loading) return;
                _selectedCourse = course;
                BackButton.Visibility = Visibility.Visible;
                PageTitle.Text = course.Name;
                await LoadFilesAsync();
            };
            ContentHost.Children.Add(card);
        }
        if (_courses.Count == 0)
            ContentHost.Children.Add(new TextBlock { Text = "没有可显示的课程。", Opacity = 0.7 });
    }

    private async Task LoadFilesAsync()
    {
        if (_selectedCourse is null || _cookie is null || _loading) return;
        _loading = true;
        var cts = new CancellationTokenSource();
        _cts = cts;
        StatusText.Text = "正在读取课件列表…";
        ContentHost.Children.Clear();
        try
        {
            _files = await _service.FetchFilesAsync(SessionWebView, _selectedCourse.Id, cts.Token);
            RenderFiles();
            StatusText.Text = _files.Count == 0
                ? "这门课程还没有课件附件。"
                : $"共 {_files.Count} 个课件文件。";
        }
        catch (Exception error) { StatusText.Text = error.Message; }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _cts = null;
            cts.Dispose();
            _loading = false;
        }
    }

    private void RenderFiles()
    {
        ContentHost.Children.Clear();
        foreach (var file in _files)
        {
            var card = CreateCard(file.Name, file.ActivityTitle);
            card.Tapped += async (_, _) => await DownloadAsync(file, card);
            ContentHost.Children.Add(card);
        }
        if (_files.Count == 0)
            ContentHost.Children.Add(new TextBlock { Text = "这门课程还没有课件附件。", Opacity = 0.7 });
    }

    private async Task DownloadAsync(TronclassFile file, Border card)
    {
        if (_cookie is null || _loading) return;
        _loading = true;
        StatusText.Text = $"正在下载 {file.Name}…";
        try
        {
            var path = await _service.DownloadAsync(_cookie ?? "", file, _cts?.Token ?? CancellationToken.None, SessionWebView);
            StatusText.Text = $"已保存到 {path}";
            await Launcher.LaunchFolderPathAsync(Path.GetDirectoryName(path));
        }
        catch (Exception error) { StatusText.Text = "下载失败：" + error.Message; }
        finally { _loading = false; }
    }

    private static Border CreateCard(string title, string subtitle)
    {
        return new Border
        {
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                    new TextBlock { Text = subtitle, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7 },
                },
            },
        };
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        _selectedCourse = null;
        BackButton.Visibility = Visibility.Collapsed;
        PageTitle.Text = "畅课课件";
        RenderCourses();
        StatusText.Text = $"共 {_courses.Count} 门课程。";
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCourse is null) _ = LoadCoursesAsync();
        else _ = LoadFilesAsync();
    }
}
