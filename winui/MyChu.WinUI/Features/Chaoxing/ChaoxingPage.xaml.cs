using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Features.Wozaichangda;
using MyChu_WinUI.Pages;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.Chaoxing;

public sealed partial class ChaoxingPage : Page
{
    private readonly ChaoxingSession _session = ChaoxingSession.Instance;
    private ChaoxingSection _section = ChaoxingSection.Courses;
    private ChaoxingPageData? _data;
    private ChaoxingException? _error;
    private bool _fromCache;
    private bool _loading;
    private bool _loadingMore;
    private bool _loginBusy;
    private bool _loginConfirming;
    private int _generation;

    public ChaoxingPage()
    {
        InitializeComponent();
        _session.StateChanged += OnSessionStateChanged;
        SectionPicker.SelectedIndex = 0;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        try
        {
            await _session.InitializeAsync();
        }
        catch (Exception error)
        {
            _error = new ChaoxingException(ChaoxingFailure.Unavailable, error.Message);
        }
        ApplyState();
        if (_session.State.HasIdentity)
        {
            _ = LoadSectionAsync(force: false);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _generation++;
        _session.StateChanged -= OnSessionStateChanged;
        base.OnNavigatedFrom(e);
    }

    private void OnSessionStateChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyState();
            if (_session.State.HasIdentity)
            {
                _ = LoadSectionAsync(force: false);
            }
        });
    }

    private void ApplyState()
    {
        var hasIdentity = _session.State.HasIdentity;
        SignedOutPanel.Visibility = hasIdentity ? Visibility.Collapsed : Visibility.Visible;
        SectionPicker.Visibility = hasIdentity ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.Visibility = hasIdentity ? Visibility.Visible : Visibility.Collapsed;
        SettingsButton.Visibility = hasIdentity ? Visibility.Visible : Visibility.Collapsed;
        if (hasIdentity)
        {
            StatusText.Text = _session.State.DisplayName is { Length: > 0 } name
                ? "当前账号：" + name
                : "UID " + _session.State.Uid;
        }
        else
        {
            StatusText.Text = "查看学习通课程、作业、考试和通知。";
            _data = null;
            _error = null;
            ItemsHost.Children.Clear();
            CountText.Text = string.Empty;
            EmptyPanel.Visibility = Visibility.Collapsed;
            BannerBorder.Visibility = Visibility.Collapsed;
        }
    }

    private void SectionPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionPicker.SelectedIndex < 0) return;
        var next = (ChaoxingSection)SectionPicker.SelectedIndex;
        if (next == _section) return;
        _section = next;
        _data = null;
        _error = null;
        _fromCache = false;
        if (_session.State.HasIdentity)
        {
            _ = LoadSectionAsync(force: false);
        }
    }

    private async Task LoadSectionAsync(bool force, bool more = false)
    {
        if (!_session.State.HasIdentity) return;
        if (more && (_loading || _loadingMore || _data?.Cursor is null)) return;
        var generation = ++_generation;
        var cursor = more ? _data?.Cursor : null;
        if (more) _loadingMore = true;
        else { _loading = true; _error = null; }
        RenderLoading();

        ChaoxingSectionResult result;
        try
        {
            result = await _session.LoadSectionAsync(_section, force || more, cursor: cursor);
        }
        catch (ChaoxingException error)
        {
            if (generation != _generation) return;
            _loading = false;
            _loadingMore = false;
            _error = error;
            Render();
            return;
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            _loading = false;
            _loadingMore = false;
            _error = new ChaoxingException(ChaoxingFailure.Unavailable, error.Message);
            Render();
            return;
        }
        if (generation != _generation) return;
        _loading = false;
        _loadingMore = false;
        _error = result.Error;
        _fromCache = result.FromCache;
        if (more && result.Data is not null)
        {
            var merged = new Dictionary<string, ChaoxingItem>(StringComparer.Ordinal);
            foreach (var item in _data?.Items ?? []) merged[item.Id] = item;
            foreach (var item in result.Data.Items) merged[item.Id] = item;
            _data = new ChaoxingPageData(merged.Values.ToList(), result.Data.FetchedAt, result.Data.Cursor);
        }
        else if (result.Data is not null)
        {
            _data = result.Data;
        }
        else if (!more && !result.FromCache)
        {
            _data = null;
        }
        Render();
    }

    private void RenderLoading()
    {
        if (_data is null)
        {
            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
            EmptyPanel.Visibility = Visibility.Collapsed;
            ItemsHost.Children.Clear();
            CountText.Text = string.Empty;
        }
        else
        {
            LoadingRing.IsActive = false;
            LoadingRing.Visibility = Visibility.Collapsed;
        }
        LoadMoreButton.Visibility = Visibility.Collapsed;
    }

    private void Render()
    {
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        UpdateBanner();
        var items = _data?.Items ?? [];
        ItemsHost.Children.Clear();
        foreach (var item in items)
        {
            ItemsHost.Children.Add(CreateItemCard(item));
        }
        CountText.Text = items.Count > 0
            ? $"共 {items.Count} 条" + (_fromCache ? " · 来自本地缓存" : string.Empty)
            : string.Empty;
        EmptyPanel.Visibility = items.Count == 0 && _error is null ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = EmptyMessage(_section);
        LoadMoreButton.Visibility = _section == ChaoxingSection.Notices && _data?.Cursor is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateBanner()
    {
        var timeText = _data is null ? string.Empty : "同步于 " + FormatTime(_data.FetchedAt, includeYear: false);
        if (_error is null && !(_fromCache && _data is not null))
        {
            BannerBorder.Visibility = Visibility.Collapsed;
            return;
        }
        BannerBorder.Visibility = Visibility.Visible;
        if (_error is not null)
        {
            BannerText.Text = _error.Message + (timeText.Length > 0 ? "（" + timeText + "）" : string.Empty);
            BannerActionButton.Content = _error.Kind == ChaoxingFailure.Authentication ? "重登" : "重试";
        }
        else
        {
            BannerText.Text = timeText;
            BannerActionButton.Content = "重试";
        }
    }

    private FrameworkElement CreateItemCard(ChaoxingItem item)
    {
        var panel = new StackPanel { Spacing = 4 };
        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var showStatus = _section is ChaoxingSection.Assignments or ChaoxingSection.Exams &&
                         !string.IsNullOrEmpty(item.StatusText);
        if (_section == ChaoxingSection.Notices && item.Unread)
        {
            var badge = CreateBadge("未读", true);
            Grid.SetColumn(badge, 1);
            titleRow.Children.Add(badge);
        }
        else if (showStatus)
        {
            var badge = CreateBadge(item.StatusText, item.NeedsAction);
            Grid.SetColumn(badge, 1);
            titleRow.Children.Add(badge);
        }
        panel.Children.Add(titleRow);
        if (!string.IsNullOrEmpty(item.CourseName))
        {
            panel.Children.Add(new TextBlock
            {
                Text = item.CourseName,
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        if (item.At is { } at)
        {
            var line = FormatTime(at, includeYear: false);
            if (item.TimeQuality == ChaoxingTimeQuality.Estimated) line = "约 " + line;
            panel.Children.Add(new TextBlock { Text = line, FontSize = 12, Opacity = 0.65 });
        }
        var button = new Button
        {
            Content = panel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 10, 14, 10),
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        AutomationProperties.SetName(button, item.Title);
        button.Click += async (_, _) => await OpenItemAsync(item);
        return button;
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

    private async Task OpenItemAsync(ChaoxingItem item)
    {
        if (_section == ChaoxingSection.Notices)
        {
            await ShowNoticeDetailAsync(item);
            return;
        }
        var uri = item.EffectiveUri;
        if (uri is null) return;
        Frame.Navigate(typeof(WebPage), new WebTarget(item.Title, uri.ToString()));
    }

    private async Task ShowNoticeDetailAsync(ChaoxingItem item)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        var meta = new List<string>();
        if (!string.IsNullOrEmpty(item.CourseName)) meta.Add(item.CourseName);
        if (item.At is { } at) meta.Add(FormatTime(at, includeYear: true));
        if (meta.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = string.Join(" · ", meta), FontSize = 12, Opacity = 0.65 });
        }
        var body = new TextBlock { Text = "正在加载…", TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(body);
        var attachmentHost = new StackPanel { Spacing = 4 };
        panel.Children.Add(attachmentHost);
        var officialUri = item.EffectiveUri;
        var openOfficial = new Button { Content = "在官方页面查看", Visibility = Visibility.Collapsed };
        panel.Children.Add(openOfficial);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "通知详情",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Width = 620 },
            CloseButtonText = "关闭",
        };
        if (officialUri is not null)
        {
            openOfficial.Click += (_, _) =>
            {
                dialog.Hide();
                Frame.Navigate(typeof(WebPage), new WebTarget(item.Title, officialUri.ToString()));
            };
        }
        _ = LoadDetailAsync();
        await dialog.ShowAsync();

        async Task LoadDetailAsync()
        {
            try
            {
                var detail = await _session.LoadNoticeDetailAsync(item.Id);
                body.Text = string.IsNullOrEmpty(detail.Text) ? "暂无正文内容。" : detail.Text;
                foreach (var attachment in detail.Attachments)
                {
                    var target = attachment;
                    var button = new Button
                    {
                        Content = attachment.Name,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                    };
                    AutomationProperties.SetName(button, "附件 " + attachment.Name);
                    button.Click += (_, _) =>
                    {
                        dialog.Hide();
                        Frame.Navigate(typeof(WebPage), new WebTarget(target.Name, target.Uri.ToString()));
                    };
                    attachmentHost.Children.Add(button);
                }
                if (officialUri is not null) openOfficial.Visibility = Visibility.Visible;
            }
            catch (ChaoxingException error)
            {
                body.Text = error.Message;
            }
            catch (Exception error)
            {
                body.Text = "通知加载失败：" + error.Message;
            }
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _ = LoadSectionAsync(force: true);
    }

    private void LoadMoreButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadSectionAsync(force: true, more: true);
    }

    private async void BannerActionButton_Click(object sender, RoutedEventArgs e)
    {
        var error = _error;
        if (error?.Kind == ChaoxingFailure.Authentication)
        {
            await StartLoginAsync();
            return;
        }
        if (error?.Kind == ChaoxingFailure.Verification)
        {
            Frame.Navigate(typeof(WebPage), new WebTarget("学习通安全验证", ChaoxingEndpoints.Profile.ToString()));
            return;
        }
        await LoadSectionAsync(force: true);
    }

    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        await StartLoginAsync();
    }

    private async Task StartLoginAsync()
    {
        if (_loginBusy) return;
        _loginBusy = true;
        try
        {
            LoginOverlay.Visibility = Visibility.Visible;
            var core = await CampusWebViewBootstrap.EnsureAsync(LoginWebView);
            core.Navigate(ChaoxingEndpoints.Login.ToString());
        }
        catch (Exception error)
        {
            StatusText.Text = "登录页加载失败：" + error.Message;
            LoginOverlay.Visibility = Visibility.Collapsed;
        }
        finally
        {
            _loginBusy = false;
        }
    }

    private static readonly string[] HarvestHosts =
    [
        "https://passport2.chaoxing.com", "https://i.chaoxing.com", "https://mooc1-api.chaoxing.com",
        "https://mooc1.chaoxing.com", "https://notice.chaoxing.com",
    ];

    private async Task<List<ChaoxingCookie>> HarvestCookiesAsync()
    {
        var result = new Dictionary<string, ChaoxingCookie>(StringComparer.Ordinal);
        var core = LoginWebView.CoreWebView2;
        if (core is null) return [];
        foreach (var origin in HarvestHosts)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) continue;
            foreach (var cookie in await core.CookieManager.GetCookiesAsync(uri.AbsoluteUri))
            {
                if (string.IsNullOrEmpty(cookie.Name)) continue;
                DateTimeOffset? expires = null;
                if (!cookie.IsSession && cookie.Expires > 0)
                {
                    try { expires = DateTimeOffset.FromUnixTimeSeconds((long)cookie.Expires); }
                    catch (ArgumentOutOfRangeException) { }
                }
                var domain = (cookie.Domain ?? string.Empty).Trim().ToLowerInvariant();
                var hostOnly = !domain.StartsWith('.');
                var item = new ChaoxingCookie(cookie.Name, cookie.Value ?? "", domain.TrimStart('.'),
                    hostOnly, string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path, expires,
                    cookie.IsSecure, cookie.IsHttpOnly);
                var key = $"{item.Name}|{item.Domain}|{item.Path}";
                result[key] = item;
            }
        }
        return result.Values.ToList();
    }

    private async void LoginWebView_NavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess) return;
        var source = sender.Source;
        if (source is null) return;
        var host = source.Host.ToLowerInvariant();
        if (host.EndsWith("chaoxing.com", StringComparison.Ordinal) &&
            !host.StartsWith("passport2.", StringComparison.Ordinal) &&
            source.AbsolutePath.StartsWith("/login", StringComparison.OrdinalIgnoreCase) == false)
        {
            await ConfirmLoginAsync();
        }
    }

    private async void LoginConfirm_Click(object sender, RoutedEventArgs e)
    {
        await ConfirmLoginAsync();
    }

    private async Task ConfirmLoginAsync()
    {
        if (_loginConfirming) return;
        _loginConfirming = true;
        LoginRing.IsActive = true;
        try
        {
            var cookies = await HarvestCookiesAsync();
            if (ChaoxingCookieNormalizer.ExtractUid(cookies) is null)
            {
                StatusText.Text = "尚未检测到学习通登录状态，请先在页面中完成登录。";
                return;
            }
            await _session.VerifyAndSignInAsync(cookies);
            LoginOverlay.Visibility = Visibility.Collapsed;
            StatusText.Text = _session.State.DisplayName is { Length: > 0 } name
                ? "已登录：" + name
                : "已登录学习通。";
            _data = null;
            _error = null;
            await LoadSectionAsync(force: true);
        }
        catch (ChaoxingException error)
        {
            StatusText.Text = error.Message;
        }
        catch (Exception error)
        {
            StatusText.Text = "登录未完成：" + error.Message;
        }
        finally
        {
            LoginRing.IsActive = false;
            _loginConfirming = false;
        }
    }

    private void LoginCancel_Click(object sender, RoutedEventArgs e)
    {
        LoginOverlay.Visibility = Visibility.Collapsed;
    }

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 10, MinWidth = 320 };
        var account = _session.State.DisplayName ?? (_session.State.Uid is null ? "未登录" : "UID " + _session.State.Uid);
        panel.Children.Add(new TextBlock { Text = "当前账号：" + account });
        var stats = await _session.CacheStatsAsync();
        panel.Children.Add(new TextBlock { Text = "本地缓存：" + FormatSize(stats.Bytes) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var relogin = new Button { Content = "重新登录" };
        var clearCache = new Button { Content = "清理缓存" };
        var signOut = new Button { Content = "退出登录" };
        buttons.Children.Add(relogin);
        buttons.Children.Add(clearCache);
        buttons.Children.Add(signOut);
        panel.Children.Add(buttons);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "学习通设置",
            Content = panel,
            CloseButtonText = "关闭",
        };
        relogin.Click += async (_, _) => { dialog.Hide(); await StartLoginAsync(); };
        clearCache.Click += async (_, _) =>
        {
            try { await _session.ClearCacheAsync(); } catch { }
            dialog.Hide();
            _data = null;
            _error = null;
            await LoadSectionAsync(force: true);
        };
        signOut.Click += async (_, _) =>
        {
            dialog.Hide();
            await _session.SignOutAsync();
            _data = null;
            _error = null;
            ApplyState();
        };
        await dialog.ShowAsync();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return (bytes / 1024.0 / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }

    private static string FormatTime(DateTimeOffset instant, bool includeYear)
    {
        var east8 = instant.ToUniversalTime().ToOffset(TimeSpan.FromHours(8));
        var date = includeYear ? east8.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : east8.ToString("MM-dd", CultureInfo.InvariantCulture);
        return date + " " + east8.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private static string EmptyMessage(ChaoxingSection section) => section switch
    {
        ChaoxingSection.Courses => "暂无学习通课程",
        ChaoxingSection.Assignments => "暂无学习通作业",
        ChaoxingSection.Exams => "暂无学习通考试",
        _ => "暂无学习通通知",
    };
}
