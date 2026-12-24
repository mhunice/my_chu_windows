using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace MyChu_WinUI;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;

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

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        MainWindowInstance = _window;
        _window.Activate();
        if (!AppDataPaths.IsIsolated) ReminderEngine.Start();
        _ = ApplyAutoStartAsync();
    }
}
