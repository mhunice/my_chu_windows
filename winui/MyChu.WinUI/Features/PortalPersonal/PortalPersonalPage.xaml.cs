using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Features.TronclassPortal;

namespace MyChu_WinUI.Features.PortalPersonal;

public sealed partial class PortalPersonalPage : Page
{
    private readonly PortalPersonalService _service = new();
    private readonly TronclassPortalService _tronclass = new();
    private Dictionary<PortalInfoKind, PortalPersonalInfo>? _statusData;
    private string? _statusError;
    private List<TronclassTodo>? _todos;
    private string? _todoError;
    private bool _statusLoading;
    private bool _todoLoading;
    private bool _balanceHidden;
    private bool _tabIsStatus = true;
    private int _statusGeneration;
    private int _todoGeneration;
    private readonly string _balancePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "portal-balance-hidden.txt");

    public PortalPersonalPage()
    {
        InitializeComponent();
        _balanceHidden = ReadBalanceHidden();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadStatusAsync(force: false);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _statusGeneration++;
        _todoGeneration++;
        base.OnNavigatedFrom(e);
    }

    private bool ReadBalanceHidden()
    {
        try
        {
            return File.Exists(_balancePath) && File.ReadAllText(_balancePath).Trim() == "1";
        }
        catch
        {
            return false;
        }
    }

    private void SaveBalanceHidden(bool hidden)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_balancePath)!);
            File.WriteAllText(_balancePath, hidden ? "1" : "0");
        }
        catch
        {
        }
    }

    private void TabPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TabPicker.SelectedIndex < 0) return;
        _tabIsStatus = TabPicker.SelectedIndex == 0;
        StatusScroll.Visibility = _tabIsStatus ? Visibility.Visible : Visibility.Collapsed;
        TodoScroll.Visibility = _tabIsStatus ? Visibility.Collapsed : Visibility.Visible;
        if (!_tabIsStatus && _todos is null && !_todoLoading)
        {
            _ = LoadTodosAsync(force: false);
        }
        if (_tabIsStatus && _statusData is null && !_statusLoading)
        {
            _ = LoadStatusAsync(force: false);
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_tabIsStatus) await LoadStatusAsync(force: true);
        else await LoadTodosAsync(force: true);
    }

    private async Task LoadStatusAsync(bool force)
    {
        if (_statusLoading) return;
        _statusLoading = true;
        var generation = ++_statusGeneration;
        if (_statusData is null)
        {
            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
        }
        StatusText.Text = "正在读取个人数据…";
        try
        {
            await _service.EnsurePageAsync(PortalWebView, CancellationToken.None);
            var data = await _service.FetchPersonalDataAsync(PortalWebView, force, CancellationToken.None);
            if (generation != _statusGeneration) return;
            _statusData = data;
            _statusError = null;
        }
        catch (PortalAuthenticationException error)
        {
            if (generation != _statusGeneration) return;
            _statusError = error.Message;
        }
        catch (PortalApiException error)
        {
            if (generation != _statusGeneration) return;
            _statusError = error.Message;
        }
        catch (Exception error)
        {
            if (generation != _statusGeneration) return;
            _statusError = "个人数据加载失败：" + error.Message;
        }
        finally
        {
            _statusLoading = false;
        }
        if (generation != _statusGeneration) return;
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        StatusText.Text = _statusError is null ? "查看校园卡、邮箱、借阅与待办。" : _statusError;
        RenderStatus();
    }

    private void RenderStatus()
    {
        StatusHost.Children.Clear();
        StatusCountText.Text = string.Empty;
        if (_statusError is not null && _statusData is null)
        {
            var message = new TextBlock { Text = _statusError, TextWrapping = TextWrapping.Wrap };
            var retry = new Button { Content = "重试" };
            retry.Click += async (_, _) => await LoadStatusAsync(force: true);
            var stack = new StackPanel { Spacing = 10 };
            stack.Children.Add(message);
            stack.Children.Add(retry);
            StatusHost.Children.Add(stack);
            return;
        }
        if (_statusError is not null)
        {
            StatusHost.Children.Add(new InfoBar
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Error,
                Title = "部分数据刷新失败",
                Message = _statusError,
            });
        }
        var data = _statusData ?? [];
        var card = data.GetValueOrDefault(PortalInfoKind.CampusCard);
        if (HasValue(card))
        {
            var value = _balanceHidden ? "***" : $"{card!.HomeValue} 元";
            StatusHost.Children.Add(CreateRow("\uE8C7", "校园卡余额", value, null, null,
                _balanceHidden, ToggleBalance));
        }
        var email = data.GetValueOrDefault(PortalInfoKind.Email);
        if (email is not null && HasValue(email))
        {
            var address = email.SubInfo.Trim();
            if (address.StartsWith("账号", StringComparison.Ordinal))
            {
                var colon = address.IndexOfAny(['：', ':']);
                if (colon >= 0) address = address[(colon + 1)..].Trim();
            }
            StatusHost.Children.Add(CreateRow("\uE715", "校园邮箱", email.MainInfo,
                address.Length > 0 ? address : null, null, false, null));
        }
        var library = data.GetValueOrDefault(PortalInfoKind.Library);
        if (library is not null)
        {
            StatusHost.Children.Add(CreateRow("\uE8F1", "图书借阅",
                $"{library.HomeValue} 本图书未归还", null, null, false, null));
        }
        var taskCenter = data.GetValueOrDefault(PortalInfoKind.TaskCenter);
        if (HasValue(taskCenter))
        {
            StatusHost.Children.Add(CreateRow("\uE9D5", "任务中心", taskCenter!.MainInfo,
                taskCenter.SubInfo, null, false, null));
        }
        if (StatusHost.Children.Count == 0)
        {
            StatusHost.Children.Add(new TextBlock
            {
                Text = "暂无个人数据。",
                Opacity = 0.65,
            });
        }
    }

    private void ToggleBalance()
    {
        _balanceHidden = !_balanceHidden;
        SaveBalanceHidden(_balanceHidden);
        RenderStatus();
    }

    private static bool HasValue(PortalPersonalInfo? info) =>
        info is not null &&
        (info.MainInfo.Trim().Length > 0 || info.SubInfo.Trim().Length > 0);

    private FrameworkElement CreateRow(string glyph, string title, string value, string? subtitle,
        string? automationName, bool balanceHidden, Action? toggleBalance)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 12, Opacity = 0.65 });
        panel.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrEmpty(subtitle))
        {
            panel.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Opacity = 0.65 });
        }
        var content = new Grid { ColumnSpacing = 10 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        titleRow.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, VerticalAlignment = VerticalAlignment.Top });
        titleRow.Children.Add(panel);
        content.Children.Add(titleRow);
        if (toggleBalance is not null)
        {
            var button = new Button
            {
                Content = balanceHidden ? "显示" : "隐藏",
                VerticalAlignment = VerticalAlignment.Top,
            };
            AutomationProperties.SetName(button, balanceHidden ? "显示余额" : "隐藏余额");
            button.Click += (_, _) => toggleBalance();
            Grid.SetColumn(button, 1);
            content.Children.Add(button);
        }
        var border = new Border
        {
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
            Child = content,
        };
        if (!string.IsNullOrEmpty(automationName)) AutomationProperties.SetName(border, automationName);
        return border;
    }

    private async Task LoadTodosAsync(bool force)
    {
        if (_todoLoading) return;
        _todoLoading = true;
        var generation = ++_todoGeneration;
        if (_todos is null)
        {
            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
        }
        StatusText.Text = "正在读取课程待办…";
        try
        {
            await _tronclass.EnsureSessionAsync(TodoWebView, CancellationToken.None);
            var todos = await _tronclass.FetchTodosAsync(TodoWebView, CancellationToken.None);
            if (generation != _todoGeneration) return;
            _todos = todos;
            _todoError = null;
        }
        catch (Exception error)
        {
            if (generation != _todoGeneration) return;
            _todoError = "待办加载失败：" + error.Message;
        }
        finally
        {
            _todoLoading = false;
        }
        if (generation != _todoGeneration) return;
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        StatusText.Text = _todoError is null ? "查看校园卡、邮箱、借阅与待办。" : _todoError;
        RenderTodos();
    }

    private void RenderTodos()
    {
        TodoHost.Children.Clear();
        TodoCountText.Text = string.Empty;
        if (_todoError is not null && _todos is null)
        {
            var retry = new Button { Content = "重试" };
            retry.Click += async (_, _) => await LoadTodosAsync(force: true);
            var stack = new StackPanel { Spacing = 10 };
            stack.Children.Add(new TextBlock { Text = _todoError, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(retry);
            TodoHost.Children.Add(stack);
            return;
        }
        var todos = _todos ?? [];
        if (todos.Count == 0)
        {
            TodoHost.Children.Add(new TextBlock { Text = "暂无待办", Opacity = 0.65 });
            return;
        }
        TodoCountText.Text = $"共 {todos.Count} 条待办";
        foreach (var todo in todos)
        {
            TodoHost.Children.Add(CreateTodoCard(todo));
        }
    }

    private FrameworkElement CreateTodoCard(TronclassTodo todo)
    {
        var panel = new StackPanel { Spacing = 4 };
        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = todo.Title,
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var chip = new Border
        {
            Background = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = TodoTypeLabel(todo.Type), FontSize = 11 },
        };
        Grid.SetColumn(chip, 1);
        titleRow.Children.Add(chip);
        panel.Children.Add(titleRow);
        if (!string.IsNullOrEmpty(todo.CourseName))
        {
            panel.Children.Add(new TextBlock
            {
                Text = todo.CourseName,
                FontSize = 12,
                Opacity = 0.65,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        var deadline = ParseDeadline(todo.EndTime);
        var overdue = deadline is not null && deadline < DateTimeOffset.Now;
        var deadlineText = deadline is null
            ? "无截止时间"
            : "截止时间 " + deadline.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
              (overdue ? "（已截止）" : string.Empty);
        panel.Children.Add(new TextBlock
        {
            Text = deadlineText + (todo.IsLocked ? "  🔒" : string.Empty),
            FontSize = 12,
            Opacity = overdue ? 1 : 0.65,
            Foreground = overdue
                ? Application.Current.Resources["SystemFillColorCriticalBrush"] as Microsoft.UI.Xaml.Media.Brush
                : null,
        });
        return new Border
        {
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
            Child = panel,
        };
    }

    private static DateTimeOffset? ParseDeadline(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
    }

    private static string TodoTypeLabel(string type) => type switch
    {
        "homework" => "作业",
        "exam" => "考试",
        "vote" => "投票",
        "discussion" => "讨论",
        _ => type.Length == 0 ? "任务" : type,
    };
}
