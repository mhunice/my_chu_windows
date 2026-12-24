using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;
using Windows.System;

namespace MyChu_WinUI.Features.TronclassRollcall;

public sealed partial class RollcallPage : Page
{
    private readonly TronclassRollcallService _service = new();
    private List<RollcallItem> _items = [];
    private RollcallItem? _selected;
    private bool _loading;
    private bool _working;
    private bool _success;
    private bool _ended;
    private bool _uncertain;
    private CancellationTokenSource _lifetime = new();
    private readonly HashSet<string> _completed = new(StringComparer.Ordinal);

    public RollcallPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_lifetime.IsCancellationRequested) _lifetime = new();
        _ = RefreshAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _lifetime.Cancel();
        CodeBox.Text = string.Empty;
        QrTextBox.Text = string.Empty;
        base.OnNavigatedFrom(e);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _success = false;
        _ended = false;
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_loading || _working) return;
        _loading = true;
        StatusText.Text = "正在读取进行中的点名…";
        try
        {
            _items = (await _service.FetchActiveAsync(SessionWebView, _lifetime.Token))
                .Where(item => !_completed.Contains(item.Id)).ToList();
            _uncertain = false;
            _lifetime.Token.ThrowIfCancellationRequested();
            StatusText.Text = $"{_items.Count} 个进行中的点名";
            _selected = _items.Count == 1
                ? _items[0]
                : _items.FirstOrDefault(item => item.Id == _selected?.Id);
            Render();
        }
        catch (OperationCanceledException) { }
        catch (RollcallException error)
        {
            StatusText.Text = error.Message;
            if (error.Failure == RollcallFailure.Authentication)
            {
                _items = [];
                _selected = null;
                Render();
                EmptyTitleText.Text = "畅课会话需要恢复";
                EmptyDetailText.Text = "请在焦点打开统一身份认证完成登录后，再刷新签到。";
                StatusText.Text = error.Message;
            }
        }
        catch (Exception error)
        {
            StatusText.Text = "读取失败：" + error.Message;
        }
        finally
        {
            _loading = false;
        }
    }


    private void Render()
    {
        ListHost.Children.Clear();
        var hasItems = _items.Count > 0;
        ContentScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        if (!hasItems)
        {
            EmptyTitleText.Text = "当前没有进行中的点名";
            EmptyDetailText.Text = "列表已刷新。数字码与二维码仅在你主动应答时提交。";
            return;
        }

        _selected ??= _items[0];
        foreach (var item in _items)
        {
            ListHost.Children.Add(CreateItemCard(item));
        }

        SelectedTitleText.Text = _selected.CourseTitle.Length == 0
            ? "课程点名"
            : _selected.CourseTitle;
        SelectedTypeText.Text = _selected.TypeLabel;
        NumberInputHost.Visibility = _selected.Type == RollcallType.Number
            ? Visibility.Visible
            : Visibility.Collapsed;
        QrInputHost.Visibility = _selected.Type == RollcallType.Qr
            ? Visibility.Visible
            : Visibility.Collapsed;
        RadarHost.Visibility = _selected.Type is RollcallType.Radar or RollcallType.Unknown
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateMessage();
    }

    private FrameworkElement CreateItemCard(RollcallItem item)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = item.CourseTitle.Length == 0 ? "课程点名" : item.CourseTitle,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        right.Children.Add(new TextBlock
        {
            Text = item.TypeLabel,
            FontSize = 12,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (item.Id == _selected?.Id)
        {
            right.Children.Add(new Border
            {
                Background = ThemeBrush("AccentFillColorDefaultBrush"),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Child = new TextBlock
                {
                    Text = "已选择",
                    FontSize = 11,
                    Foreground = ThemeBrush("TextOnAccentFillColorPrimaryBrush"),
                },
            });
        }
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        var card = new Border
        {
            Background = ThemeBrush(item.Id == _selected?.Id
                ? "CardBackgroundFillColorSecondaryBrush"
                : "CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 8, 14, 8),
            Child = grid,
        };
        card.Tapped += (_, _) =>
        {
            if (_working || _loading) return;
            _selected = item;
            _success = false;
            _ended = false;
            CodeBox.Text = string.Empty;
            QrTextBox.Text = string.Empty;
            Render();
        };
        return card;
    }

    private void UpdateMessage()
    {
        if (_success || _ended || _uncertain)
        {
            MessageText.Text = _success ? "应答成功" : _ended ? "本次点名已结束。" : "应答结果待确认，请先刷新签到状态，不要重复提交。";
            MessageText.Visibility = Visibility.Visible;
            AnswerButton.IsEnabled = false;
            AnswerQrButton.IsEnabled = false;
            return;
        }
        MessageText.Visibility = Visibility.Collapsed;
        AnswerButton.IsEnabled = !_working && NumberCodePattern.IsMatch(CodeBox.Text);
        AnswerQrButton.IsEnabled = !_working && QrTextBox.Text.Trim().Length > 0;
    }

    private void CodeInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (AnswerQrButton is not null && AnswerButton is not null) UpdateMessage();
    }

    private static readonly System.Text.RegularExpressions.Regex NumberCodePattern =
        new("^[0-9]{4}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private async void CodeBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        if (AnswerButton.IsEnabled)
        {
            _ = SubmitNumberAsync();
        }
    }

    private async void AnswerButton_Click(object sender, RoutedEventArgs e)
    {
        await SubmitNumberAsync();
    }

    private async Task SubmitNumberAsync()
    {
        if (_selected is null || _working || _success || _ended || _uncertain || _loading) return;
        var code = CodeBox.Text;
        if (!NumberCodePattern.IsMatch(code)) return;
        _working = true;
        UpdateMessage();
        StatusText.Text = "正在应答…";
        try
        {
            await _service.AnswerNumberAsync(_selected, code, SessionWebView, _lifetime.Token);
            _completed.Add(_selected.Id);
            _success = true;
            StatusText.Text = "应答成功";
            UpdateMessage();
        }
        catch (OperationCanceledException) { }
        catch (RollcallException error)
        {
            StatusText.Text = error.Message;
            _ended = error.Failure == RollcallFailure.Ended;
            _uncertain = error.Failure == RollcallFailure.Uncertain;
            UpdateMessage();
        }
        catch (Exception error)
        {
            StatusText.Text = "应答失败：" + error.Message;
        }
        finally
        {
            _working = false;
            UpdateMessage();
        }
    }

    private void QrTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        if (AnswerQrButton.IsEnabled)
        {
            _ = SubmitQrAsync();
        }
    }

    private async void AnswerQrButton_Click(object sender, RoutedEventArgs e)
    {
        await SubmitQrAsync();
    }

    private async Task SubmitQrAsync()
    {
        if (_selected is null || _working || _success || _ended || _uncertain || _loading) return;
        var raw = QrTextBox.Text;
        if (raw.Trim().Length == 0) return;
        _working = true;
        UpdateMessage();
        StatusText.Text = "正在解析二维码…";
        try
        {
            var decoded = TronclassRollcallService.DecodeQr(raw, _selected);
            if (decoded.Qr is null)
            {
                StatusText.Text = decoded.FailureMessage ?? "二维码无法识别，请重新扫描。";
                return;
            }
            StatusText.Text = "正在应答…";
            await _service.AnswerQrAsync(_selected, decoded.Qr, SessionWebView, _lifetime.Token);
            _completed.Add(_selected.Id);
            _success = true;
            StatusText.Text = "应答成功";
            UpdateMessage();
        }
        catch (OperationCanceledException) { }
        catch (RollcallException error)
        {
            StatusText.Text = error.Message;
            _ended = error.Failure == RollcallFailure.Ended;
            _uncertain = error.Failure == RollcallFailure.Uncertain;
            UpdateMessage();
        }
        catch (Exception error)
        {
            StatusText.Text = "应答失败：" + error.Message;
        }
        finally
        {
            _working = false;
            UpdateMessage();
        }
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
