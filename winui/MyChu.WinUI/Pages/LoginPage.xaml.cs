using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

public sealed partial class LoginPage : Page
{
    private const string LoginUrl = "https://ids.chd.edu.cn/authserver/login?service=https%3A%2F%2Fportal.chd.edu.cn%2F";
    private bool _returnScheduled;

    public LoginPage() { InitializeComponent(); }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _returnScheduled = false;
        CampusWebViewBootstrap.AuthenticationStatusChanged += UpdateAuthStatus;
        CampusAuthState.Changed += OnAuthStateChanged;
        try
        {
            var core = await CampusWebViewBootstrap.EnsureAsync(AuthWebView);
            core.Navigate(LoginUrl + (e.Parameter is true ? "&renew=true" : ""));
        }
        catch (Exception error) { StatusText.Text = "认证页初始化失败：" + error.Message; }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        CampusWebViewBootstrap.AuthenticationStatusChanged -= UpdateAuthStatus;
        CampusAuthState.Changed -= OnAuthStateChanged;
        base.OnNavigatedFrom(e);
    }

    private void UpdateAuthStatus() => DispatcherQueue.TryEnqueue(() =>
        StatusText.Text = CampusWebViewBootstrap.StatusMessage);

    private async void OnAuthStateChanged()
    {
        if (!CampusAuthState.IsSignedIn || _returnScheduled) return;
        _returnScheduled = true;
        StatusText.Text = SilentLoginService.StorageError ?? "统一认证已验证成功，正在返回…";
        await Task.Delay(400);
        if (ReferenceEquals(Frame.Content, this) && Frame.CanGoBack) Frame.GoBack();
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private void AuthWebView_NavigationStarting(WebView2 sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationStartingEventArgs args)
        => StatusText.Text = "正在验证统一认证会话…";

    private void AuthWebView_NavigationCompleted(WebView2 sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess) StatusText.Text = "页面加载失败：" + args.WebErrorStatus;
        else UpdateAuthStatus();
        // Only the bootstrap's verified CAS -> service return can complete login.
    }
}
