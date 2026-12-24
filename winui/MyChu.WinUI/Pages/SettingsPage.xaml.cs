using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Controls;
using MyChu_WinUI.Features.PortalPersonal;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly PortalPersonalService _portalService = new();
    private AppPreferences _preferences = new();
    private List<CampusWeatherOption> _campuses = [];
    private int _generation;
    private CancellationTokenSource? _cts;

    public SettingsPage()
    {
        InitializeComponent();
        CredentialStatusText.Text = SilentLoginService.HasSavedCredential
            ? "本机已有加密登录凭据，会话失效后会自动重登。"
            : "尚未保存账号密码，登录一次后可在本机加密保存并自动重登。";
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _generation++;
        _cts?.Cancel();
        base.OnNavigatedFrom(e);
    }

    private void Scroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ContentPanel.Width = Math.Min(1000, e.NewSize.Width);
    }

    private async Task LoadAsync()
    {
        var generation = ++_generation;
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var token = cts.Token;

        _preferences = await PreferencesStore.LoadAsync();
        _campuses = await CampusWeatherService.LoadCampusesAsync();
        if (generation != _generation) return;
        DispatcherQueue.TryEnqueue(RenderCards);

        if (CampusAuthState.IsSignedIn)
        {
            _ = LoadIdentityAsync(generation, token);
        }
        else
        {
            NameText.Text = "未登录";
            IdentityText.Visibility = Visibility.Collapsed;
        }
        _ = LoadNetworkAsync(generation, token);
    }

    private void RenderCards()
    {
        var campus = _campuses.FirstOrDefault(item => item.Id == _preferences.CampusId);
        var campusLabel = campus?.DisplayName ?? _preferences.CampusId;

        PreferencesHost.Children.Clear();
        PreferencesHost.Children.Add(SettingCard.Create(
            "\uE790", "外观与主题", "主题模式与深色背景", null,
            () => Frame.Navigate(typeof(AppearanceThemePage))));
        PreferencesHost.Children.Add(SettingCard.Create(
            "\uE707", "校区设置", "默认校区（用于天气与校园信息）", campusLabel,
            () => _ = ShowCampusDialogAsync()));
        PreferencesHost.Children.Add(SettingCard.Create(
            "\uE7E7", "通知与提醒", "课前/考试/待办截止提醒与提前时间", null,
            () => Frame.Navigate(typeof(NotificationSettingsPage))));

        AboutHost.Children.Clear();
        AboutHost.Children.Add(SettingCard.Create(
            "\uE81C", "更新日志", "查看各版本更新内容", null,
            () => Frame.Navigate(typeof(ReleaseNotesPage))));
        AboutHost.Children.Add(SettingCard.Create(
            "\uE946", "关于", "MyCHU Windows 客户端信息", null,
            () => Frame.Navigate(typeof(AboutPage))));
        AboutHost.Children.Add(SettingCard.Create(
            "\uE72D", "分享本应用", "复制下载链接", null,
            () => _ = ShareAppAsync()));
    }

    private async Task LoadIdentityAsync(int generation, CancellationToken token)
    {
        try
        {
            var identity = await _portalService.FetchIdentityAsync(IdentityWebView, token);
            if (token.IsCancellationRequested || generation != _generation) return;
            if (identity is null || identity.Name.Length == 0)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    NameText.Text = "已登录（姓名未知）";
                    IdentityText.Visibility = Visibility.Collapsed;
                });
                return;
            }
            var identityLine = string.Join(" · ",
                new[] { identity.Uid, identity.Identity }.Where(value => value.Length > 0));
            DispatcherQueue.TryEnqueue(() =>
            {
                NameText.Text = identity.Name;
                IdentityText.Text = identityLine;
                IdentityText.Visibility = identityLine.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            });
        }
        catch
        {
        }
    }

    private async Task LoadNetworkAsync(int generation, CancellationToken token)
    {
        var status = await IpStatusService.FetchAsync();
        if (token.IsCancellationRequested || generation != _generation) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            NetworkText.Text = status is null ? "网络状态暂不可用" : "网络状态：" + status.Label;
        });
    }

    private async Task ShowCampusDialogAsync()
    {
        if (_campuses.Count == 0) return;
        var panel = new StackPanel { Spacing = 4 };
        var group = new RadioButtons { Header = "默认校区" };
        foreach (var campus in _campuses) group.Items.Add(campus.DisplayName);
        var selectedIndex = _campuses.FindIndex(item => item.Id == _preferences.CampusId);
        group.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        panel.Children.Add(group);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "校区设置",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var index = group.SelectedIndex;
        if (index < 0 || index >= _campuses.Count) return;
        _preferences.CampusId = _campuses[index].Id;
        await PreferencesStore.SaveAsync(_preferences);
        RenderCards();
    }

    private async Task ShareAppAsync()
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText("点击下载MyCHU: https://mychu.rinn.moe");
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "分享本应用",
                Content = "已复制下载链接：https://mychu.rinn.moe",
                CloseButtonText = "知道了",
            };
            await dialog.ShowAsync();
        }
        catch
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "分享本应用",
                Content = "下载链接：https://mychu.rinn.moe",
                CloseButtonText = "知道了",
            };
            await dialog.ShowAsync();
        }
    }

    private void AccountButton_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(LoginPage));

    private void VerifyAutomaticLogin_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(LoginPage), true);

    private void ForgetCredential_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SilentLoginService.Clear();
            CredentialStatusText.Text = "已忘记本机凭据；当前网页会话不受影响，下次过期将需要手动登录。";
        }
        catch
        {
            CredentialStatusText.Text = "删除加密凭据失败，请重试。";
        }
    }
}
