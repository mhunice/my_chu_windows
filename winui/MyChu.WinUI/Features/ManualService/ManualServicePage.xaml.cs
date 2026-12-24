using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.ManualService;

/// <summary>
/// Shared WebView2 host for modules whose upstream site is not integrated
/// with unified auth. The browser profile persists cookies and localStorage
/// across restarts, mirroring the Flutter ManualLoginWebViewPage.
/// A mobile UA is set so the site serves its mobile layout, and CSS is
/// injected after each page load to center the content at a phone width,
/// making the H5 page look natural in a desktop window.
/// </summary>
public sealed partial class ManualServicePage : Page
{
    private string? _entryUrl;
    private string? _title;

    public ManualServicePage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not ManualServiceParameter parameter) return;
        _entryUrl = parameter.EntryUrl;
        _title = parameter.Title;
        PageTitle.Text = parameter.Title;
        SetLoading();
        try
        {
            var core = await CampusWebViewBootstrap.EnsureAsync(ServiceWebView);
            core.Settings.UserAgent =
                "Mozilla/5.0 (Linux; Android 12; Pixel 6) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36";
            // Inject at document start so the style persists through SPA route
            // changes. The phone-width CSS makes the H5 page render naturally
            // in a desktop window; DPI scaling is handled by WebView2 itself.
            await core.AddScriptToExecuteOnDocumentCreatedAsync("""
(function () {
  var meta = document.querySelector('meta[name="viewport"]');
  if (!meta) { meta = document.createElement('meta'); meta.name = 'viewport'; document.head.appendChild(meta); }
  meta.content = 'width=device-width, initial-scale=1';
  var style = document.createElement('style');
  style.id = 'mychu-phone';
  style.textContent = 'body{max-width:400px!important;margin:0 auto!important;min-height:100vh;box-shadow:0 0 12px rgba(0,0,0,0.08);}';
  document.head.appendChild(style);
  // Re-add after SPA route changes wipe the DOM.
  new MutationObserver(function () {
    if (!document.getElementById('mychu-phone')) {
      var s = document.createElement('style'); s.id = 'mychu-phone';
      s.textContent = style.textContent;
      document.head.appendChild(s);
    }
  }).observe(document.documentElement, { childList: true, subtree: false });
})();
""");
            if (parameter.OnBeforeLoad is not null)
                await core.AddScriptToExecuteOnDocumentCreatedAsync(parameter.OnBeforeLoad);
            if (_entryUrl is not null) ServiceWebView.Source = new Uri(_entryUrl);
        }
        catch (Exception error)
        {
            StatusText.Text = "页面初始化失败：" + error.Message;
            LoadingRing.IsActive = false;
            LoadingText.Text = "页面初始化失败，请返回后重试。";
            LoadingOverlay.Visibility = Visibility.Visible;
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private void SetLoading()
    {
        LoadingText.Text = "正在加载网页…";
        LoadingRing.IsActive = true;
        LoadingOverlay.Visibility = Visibility.Visible;
        StatusText.Text = "正在加载…";
    }

    private void ServiceWebView_NavigationStarting(WebView2 sender,
        CoreWebView2NavigationStartingEventArgs args) => SetLoading();

    private void ServiceWebView_NavigationCompleted(WebView2 sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs args)
    {
        StatusText.Text = args.IsSuccess ? "页面已加载。" : $"页面加载失败：{args.WebErrorStatus}";
        LoadingRing.IsActive = false;
        LoadingText.Text = StatusText.Text;
        LoadingOverlay.Visibility = args.IsSuccess ? Visibility.Collapsed : Visibility.Visible;
    }
}

public sealed record ManualServiceParameter(string Title, string EntryUrl, string? OnBeforeLoad = null);
