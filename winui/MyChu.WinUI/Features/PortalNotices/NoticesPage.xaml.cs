using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;
using Windows.System;

namespace MyChu_WinUI.Features.PortalNotices;

public sealed partial class NoticesPage : Page
{
    private readonly MobileCampusNoticeService _service = new();
    private List<NoticeColumn> _columns = [];
    private string? _selectedTagId;
    private string _query = string.Empty;
    private int _pageNumber;
    private bool _hasMore;
    private bool _loading;
    private bool _updatingColumn;
    private int _generation;

    public NoticesPage()
    {
        InitializeComponent();
    }

    private void HeaderGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 720;
        if (compact)
        {
            HeaderTitleColumn.Width = GridLength.Auto;
            HeaderColumnColumn.Width = GridLength.Auto;
            HeaderSearchColumn.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(TitlePanel, 0);
            Grid.SetColumn(TitlePanel, 0);
            Grid.SetColumnSpan(TitlePanel, 3);
            Grid.SetRow(ColumnPicker, 1);
            Grid.SetColumn(ColumnPicker, 0);
            Grid.SetRow(SearchBox, 1);
            Grid.SetColumn(SearchBox, 1);
            Grid.SetColumnSpan(SearchBox, 2);
            SearchBox.MaxWidth = double.PositiveInfinity;
        }
        else
        {
            HeaderTitleColumn.Width = new GridLength(1, GridUnitType.Star);
            HeaderColumnColumn.Width = GridLength.Auto;
            HeaderSearchColumn.Width = GridLength.Auto;
            Grid.SetRow(TitlePanel, 0);
            Grid.SetColumn(TitlePanel, 0);
            Grid.SetColumnSpan(TitlePanel, 1);
            Grid.SetRow(ColumnPicker, 0);
            Grid.SetColumn(ColumnPicker, 1);
            Grid.SetRow(SearchBox, 0);
            Grid.SetColumn(SearchBox, 2);
            Grid.SetColumnSpan(SearchBox, 1);
            SearchBox.MaxWidth = 320;
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        _ = LoadNoticesAsync(reset: true);
        try
        {
            _columns = await _service.FetchColumnsAsync(CancellationToken.None);
            _updatingColumn = true;
            try
            {
                var items = new List<string> { "全部栏目" };
                items.AddRange(_columns.Select(column => column.TagName));
                ColumnPicker.ItemsSource = items;
                ColumnPicker.SelectedIndex = 0;
            }
            finally
            {
                _updatingColumn = false;
            }
        }
        catch
        {
            // Column options are a filter nicety; the list itself still works.
        }
    }

    /// <summary>
    /// The mobile campus exchange needs the CAS cookies. Capture them from the
    /// shared WebView2 profile (hidden) before the token bootstrap runs.
    /// </summary>
    private async Task CaptureSessionCookiesAsync(CancellationToken cancellationToken)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(SessionWebView);
        await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core, cancellationToken);
        await WebViewSessionStore.CaptureAsync(core, WebViewSessionStore.CampusAuthOrigins);
    }

    private async void ColumnPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingColumn) return;
        var index = ColumnPicker.SelectedIndex;
        _selectedTagId = index is > 0 and var i && i - 1 < _columns.Count
            ? _columns[i - 1].TagId
            : null;
        await LoadNoticesAsync(reset: true);
    }

    private async void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        _query = SearchBox.Text;
        await LoadNoticesAsync(reset: true);
    }

    private async void LoadMoreButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadNoticesAsync(reset: false);
    }

    private async Task LoadNoticesAsync(bool reset)
    {
        if (_loading) return;
        var generation = ++_generation;
        _loading = true;
        if (reset)
        {
            _pageNumber = 0;
            NoticeListHost.Children.Clear();
            StatusText.Text = _query.Length > 0
                ? $"搜索“{_query}”…"
                : "正在读取通知…";
        }
        try
        {
            await CaptureSessionCookiesAsync(CancellationToken.None);
            List<PortalNotice> items;
            if (_query.Length > 0)
            {
                // Search groups surface the latest theme per column.
                items = await _service.SearchAsync(_query, CancellationToken.None);
                _hasMore = false;
            }
            else
            {
                var nextPage = _pageNumber + 1;
                items = await _service.FetchListPageAsync(
                    nextPage,
                    _selectedTagId,
                    null,
                    10,
                    CancellationToken.None);
                _pageNumber = nextPage;
                _hasMore = items.Count == 10;
            }

            if (generation != _generation) return;
            StatusText.Text = _query.Length > 0
                ? $"搜索“{_query}” · {items.Count} 条结果"
                : $"第 {_pageNumber} 页 · 累计 {NoticeListHost.Children.Count + items.Count} 条";
            foreach (var notice in items)
            {
                NoticeListHost.Children.Add(CreateNoticeCard(notice));
            }
            LoadMoreButton.Visibility = reset || _hasMore
                ? LoadMoreButton.Visibility
                : Visibility.Collapsed;
            if (reset)
            {
                LoadMoreButton.Visibility = _hasMore && _query.Length == 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                ContentScroll.Visibility = items.Count > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                EmptyPanel.Visibility = items.Count == 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                if (items.Count == 0)
                {
                    EmptyTitleText.Text = _query.Length > 0 ? "没有匹配的公告" : "暂无公告";
                    EmptyDetailText.Text = "通知公告会复用统一身份会话。";
                }
            }
            else
            {
                ContentScroll.Visibility = Visibility.Visible;
                EmptyPanel.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            StatusText.Text = "读取失败：" + error.Message;
            if (reset && NoticeListHost.Children.Count == 0)
            {
                ContentScroll.Visibility = Visibility.Collapsed;
                EmptyPanel.Visibility = Visibility.Visible;
                EmptyTitleText.Text = "通知读取失败";
                EmptyDetailText.Text = error.Message;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private FrameworkElement CreateNoticeCard(PortalNotice notice)
    {
        var stack = new StackPanel { Spacing = 3 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        titleRow.Children.Add(new TextBlock
        {
            Text = notice.Title,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        if (notice.Pinned)
        {
            titleRow.Children.Add(new Border
            {
                Background = ThemeBrush("AccentFillColorDefaultBrush"),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "置顶",
                    FontSize = 10,
                    Foreground = ThemeBrush("TextOnAccentFillColorPrimaryBrush"),
                },
            });
        }
        stack.Children.Add(titleRow);

        var meta = string.Join(" · ", new[]
        {
            notice.Department,
            notice.PublishedAt,
            notice.Column,
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
        if (meta.Length > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 12,
                Opacity = 0.65,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        var card = new Border
        {
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10),
            Child = stack,
        };
        card.Tapped += async (_, _) => await OpenDetailAsync(notice);
        return card;
    }

    private async Task OpenDetailAsync(PortalNotice notice)
    {
        try
        {
            await CampusWebViewBootstrap.EnsureAsync(DetailWebView);
            DetailWebView.WebMessageReceived -= OnDetailWebMessage;
            DetailWebView.WebMessageReceived += OnDetailWebMessage;
            var detail = await _service.FetchDetailAsync(
                notice.Id,
                notice.TagId,
                CancellationToken.None);
            DetailTitleText.Text = detail.Title;
            DetailMetaText.Text = string.Join(" · ", new[]
            {
                detail.Department,
                detail.PublishedAt,
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            DetailWebView.NavigateToString(WrapDetailHtml(detail));
            DetailOverlay.Visibility = Visibility.Visible;
        }
        catch (Exception error)
        {
            StatusText.Text = "正文读取失败：" + error.Message;
        }
    }

    private async void OnDetailWebMessage(
        WebView2 sender,
        Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var json = args.WebMessageAsJson;
            using var document = System.Text.Json.JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("url", out var urlElement) ||
                urlElement.ValueKind != System.Text.Json.JsonValueKind.String)
            {
                return;
            }
            var url = urlElement.GetString();
            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https"))
            {
                return;
            }
            await Launcher.LaunchUriAsync(uri);
        }
        catch
        {
        }
    }

    private void CloseDetailButton_Click(object sender, RoutedEventArgs e)
    {
        DetailOverlay.Visibility = Visibility.Collapsed;
        DetailWebView.NavigateToString("<html><body></body></html>");
    }

    private static string WrapDetailHtml(NoticeDetail detail)
    {
        var title = EscapeHtml(detail.Title);
        var meta = EscapeHtml(string.Join(" · ", new[]
        {
            detail.Department,
            detail.PublishedAt,
        }.Where(value => !string.IsNullOrWhiteSpace(value))));
        var styleBody = """
  body { font-family: "Segoe UI", "Microsoft YaHei UI", sans-serif; margin: 20px; color: #1a1a1a; background: #ffffff; }
  img { max-width: 100%; height: auto; }
  a { color: #2563eb; }
""";
        var linkScript = """
(function () {
  document.addEventListener('click', function (event) {
    var node = event.target;
    while (node && node.tagName !== 'A') node = node.parentElement;
    if (!node || !node.href) return;
    event.preventDefault();
    window.chrome.webview.postMessage(JSON.stringify({ type: 'mychu-open-link', url: node.href }));
  }, true);
})();
""";
        // Relative attachment/image URLs resolve against the mobile campus
        // host; links open in the system browser like the Flutter app.
        return $"""
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<base href="https://app.chd.edu.cn/" />
<style>{styleBody}</style>
<script>{linkScript}</script>
</head>
<body>
<h2 style="margin-top:0">{title}</h2>
<p style="color:#666;font-size:13px">{meta}</p>
<div>{detail.ContentHtml}</div>
</body>
</html>
""";
    }

    private static string EscapeHtml(string value)
    {
        return value
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;");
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
