using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Data;
using MyChu_WinUI.Features.Wozaichangda;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

/// <summary>
/// WebView2 host used for modules whose campus service is web-first. The
/// WebView2 profile is shared with the native auth page, so the CAS ticket
/// cookie is reused across service pages.
/// </summary>
public sealed partial class WebPage : Page
{
    private string? _url;
    private string _title = string.Empty;

    public WebPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        string? title = null;
        string? url = null;
        if (e.Parameter is AppEntry entry && entry.HasWebEntry)
        {
            title = entry.Name;
            url = entry.Url;
        }
        else if (e.Parameter is WebTarget target)
        {
            title = target.Title;
            url = target.Url;
        }
        if (url is null) return;
        _title = title ?? string.Empty;
        _url = url;
        PageTitle.Text = _title;
        SetLoading();
        try
        {
            var core = await CampusWebViewBootstrap.EnsureAsync(ServiceWebView);
            if (Uri.TryCreate(url, UriKind.Absolute, out var chaoxingTarget) &&
                (chaoxingTarget.Host == "chaoxing.com" || chaoxingTarget.Host.EndsWith(".chaoxing.com", StringComparison.Ordinal)))
            {
                try
                {
                    await MyChu_WinUI.Features.Chaoxing.ChaoxingSession.Instance.SeedWebViewAsync(core);
                }
                catch
                {
                }
            }
            if (Uri.TryCreate(url, UriKind.Absolute, out var zhihuishuTarget) &&
                (zhihuishuTarget.Host == "zhihuishu.com" ||
                 zhihuishuTarget.Host.EndsWith(".zhihuishu.com", StringComparison.Ordinal)))
            {
                try
                {
                    await MyChu_WinUI.Features.Zhihuishu.ZhihuishuSession.Instance.SeedWebViewAsync(core);
                }
                catch
                {
                }
            }
            if (IsMailUrl(url))
            {
                await MailSessionService.RestoreAsync(core);
            }
            ServiceWebView.Source = new Uri(url);
        }
        catch
        {
            PageStatus.Text = "页面初始化失败，请刷新重试。";
            ShowLoadError(PageStatus.Text);
        }
    }

    private void SetLoading()
    {
        LoadingText.Text = "正在加载网页…";
        LoadingRing.IsActive = true;
        LoadingOverlay.Visibility = Visibility.Visible;
        PageStatus.Text = "正在加载…";
    }

    private void ShowLoadError(string message)
    {
        LoadingRing.IsActive = false;
        LoadingText.Text = message;
        LoadingOverlay.Visibility = Visibility.Visible;
    }

    private void ServiceWebView_NavigationStarting(WebView2 sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationStartingEventArgs args) => SetLoading();

    private static bool IsMailUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Host.Equals("mail.chd.edu.cn", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("163.chd.edu.cn", StringComparison.OrdinalIgnoreCase));

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        if (_url is not null)
        {
            SetLoading();
            if (ServiceWebView.CoreWebView2 is { } core)
                core.Reload();
            else
                ServiceWebView.Source = new Uri(_url);
        }
    }

    private async void ServiceWebView_NavigationCompleted(
        WebView2 sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            PageStatus.Text = $"页面加载失败：{args.WebErrorStatus}";
            ShowLoadError(PageStatus.Text);
            return;
        }

        LoadingRing.IsActive = false;
        LoadingOverlay.Visibility = Visibility.Collapsed;
        PageStatus.Text = "页面已加载。需要统一身份认证时，请在该页面内完成登录。";
        var core = sender.CoreWebView2;
        if (core == null || _url is not { } url) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;

        if (IsMailUrl(sender.Source?.AbsoluteUri))
        {
            await MailSessionService.SaveAsync(core);
        }
        try
        {
            await WebViewSessionStore.CaptureAsync(
                core,
                WebViewSessionStore.CampusAuthOrigins
                    .Append($"{uri.Scheme}://{uri.Host}"));
        }
        catch
        {
            // A failed capture leaves the next API call to demand a fresh
            // login; the web page itself remains usable.
        }
    }
}
