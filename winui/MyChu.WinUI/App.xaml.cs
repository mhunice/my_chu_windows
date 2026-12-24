using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;
using Microsoft.Windows.AppLifecycle;
using System.Security.Cryptography;
using System.Text;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace MyChu_WinUI;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private MainWindow? _window;
    private TrayIconService? _trayIcon;
    private AppInstance? _instance;
    private bool _exiting;
    private bool _initialActivationWasBackground;
    private bool _closePromptOpen;

    private async Task HandleCloseAsync()
    {
        if (_window is null || _closePromptOpen) return;
        _closePromptOpen = true;
        try
        {
            var preferences = await PreferencesStore.LoadAsync();
            if (preferences.CloseBehavior == "exit") { ExitApplication(); return; }
            if (preferences.CloseBehavior == "tray") { _window.AppWindow.Hide(); return; }
            if (_window.Content is not FrameworkElement { XamlRoot: { } xamlRoot }) return;
            var remember = new CheckBox { Content = "记住我的选择（可在通知与提醒中修改）" };
            var panel = new StackPanel { Spacing = 14 };
            panel.Children.Add(new TextBlock
            {
                Text = "留在后台后窗口会缩小到右下角托盘，课前、考试和待办提醒继续运行。直接退出后将停止提醒。",
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(remember);
            var dialog = new ContentDialog
            {
                XamlRoot = xamlRoot,
                RequestedTheme = xamlRoot.Content is FrameworkElement root ? root.ActualTheme : ElementTheme.Default,
                Title = "关闭 MyCHU",
                Content = panel,
                PrimaryButtonText = "留在后台",
                SecondaryButtonText = "直接退出",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None) return;
            if (remember.IsChecked == true)
            {
                preferences.CloseBehavior = result == ContentDialogResult.Primary ? "tray" : "exit";
                await PreferencesStore.SaveAsync(preferences);
            }
            if (result == ContentDialogResult.Primary) _window.AppWindow.Hide();
            else ExitApplication();
        }
        catch
        {
            // If another modal dialog is open, leave the window visible rather than
            // hiding it unexpectedly or silently discarding the user's choice.
            ShowMainWindow();
        }
        finally { _closePromptOpen = false; }
    }

    public static bool IsBackgroundLaunch(AppActivationArguments? activation = null) =>
        Environment.GetCommandLineArgs().Any(argument => argument.Equals("--background", StringComparison.OrdinalIgnoreCase)) ||
        activation?.Kind == ExtendedActivationKind.StartupTask;

    public void ShowMainWindow()
    {
        if (_window is null) return;
        _window.AppWindow.Show();
        if (_window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter &&
            presenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
            presenter.Restore();
        _window.Activate();
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        _trayIcon?.Dispose();
        _trayIcon = null;
        ReminderEngine.Stop();
        _window?.Close();
        Exit();
    }

    /// <summary>当前主窗口（外观设置需要访问窗口内容根元素）。</summary>
    public static Window? MainWindowInstance { get; private set; }
    
    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();
        CampusAuthState.Initialize();
        SilentLoginService.Initialize();
        // A page-level unexpected exception must not take the whole app down;
        // the affected page simply shows its error state instead.
        UnhandledException += (_, args) =>
        {
            args.Handled = true;
            System.Diagnostics.Debug.WriteLine(args.Message);
        };
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    private static async Task ApplyAutoStartAsync()
    {
        if (AppDataPaths.IsIsolated) return;
        try
        {
            var preferences = await PreferencesStore.LoadAsync();
            await AutoStartService.SetEnabledAsync(preferences.AutoStart);
        }
        catch
        {
        }
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        _initialActivationWasBackground = IsBackgroundLaunch(activation);
        try
        {
            var profileKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppDataPaths.Root.ToUpperInvariant())))[..24];
            _instance = AppInstance.FindOrRegisterForKey($"MyCHU-{profileKey}");
            if (!_instance.IsCurrent)
            {
                await _instance.RedirectActivationToAsync(activation);
                Exit();
                return;
            }
            _instance.Activated += (_, redirected) =>
            {
                // A second ordinary launch restores the existing tray instance.
                // A duplicate startup-task activation must not pop up a window.
                if (redirected.Kind == ExtendedActivationKind.StartupTask) return;
                if (redirected.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch &&
                    launch.Arguments.Contains("--background", StringComparison.OrdinalIgnoreCase)) return;
                if (redirected.Data is Windows.ApplicationModel.Activation.ICommandLineActivatedEventArgs commandLine &&
                    commandLine.Operation.Arguments.Contains("--background", StringComparison.OrdinalIgnoreCase)) return;
                _window?.DispatcherQueue.TryEnqueue(ShowMainWindow);
            };
        }
        catch
        {
            // An unavailable lifecycle API must not prevent an ordinary launch.
        }

        _window = new MainWindow();
        MainWindowInstance = _window;
        _trayIcon = new TrayIconService(_window, ShowMainWindow, ExitApplication);
        _window.AppWindow.Closing += (sender, closing) =>
        {
            if (_exiting || _trayIcon?.IsAvailable != true) return;
            closing.Cancel = true;
            _ = HandleCloseAsync();
        };
        _window.Closed += (_, _) =>
        {
            _trayIcon?.Dispose();
            _trayIcon = null;
            ReminderEngine.Stop();
        };
        // Constructing the window creates its HWND without displaying it.
        // Never hide a startup window unless a working tray entry can reopen it.
        if (!_initialActivationWasBackground || !_trayIcon.IsAvailable)
            _window.Activate();
        ReminderEngine.Start();
        _ = ApplyAutoStartAsync();
    }
}
