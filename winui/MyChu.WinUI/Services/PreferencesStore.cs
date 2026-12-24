using System.Text.Json;

namespace MyChu_WinUI.Services;

/// <summary>设备级偏好：校区、外观主题（与账号/会话无关）。</summary>
public sealed class AppPreferences
{
    public string CampusId { get; set; } = "weishui";
    public string ThemeMode { get; set; } = "auto";
    public bool PureBlack { get; set; }

    /// <summary>课表：显示非本周课程（默认显示）。</summary>
    public bool ScheduleShowNonCurrent { get; set; } = true;

    /// <summary>课表：不显示周末。</summary>
    public bool ScheduleHideWeekend { get; set; }

    /// <summary>开机自启动（未打包 exe 写入 HKCU Run，供后台提醒使用）。</summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>关闭窗口：ask / tray / exit。</summary>
    public string CloseBehavior { get; set; } = "ask";
}

public static class PreferencesStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static string FilePath => Path.Combine(
        AppDataPaths.Root, "preferences.json");

    public static async Task<AppPreferences> LoadAsync()
    {
        await Gate.WaitAsync();
        try
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var text = await File.ReadAllTextAsync(FilePath);
                    var loaded = JsonSerializer.Deserialize<AppPreferences>(text, Options);
                    if (loaded is not null) return loaded;
                }
            }
            catch
            {
            }
            return new AppPreferences();
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task SaveAsync(AppPreferences preferences)
    {
        await Gate.WaitAsync();
        try
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(preferences, Options));
            }
            catch
            {
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}

/// <summary>把外观偏好应用到窗口内容根元素。</summary>
public static class ThemeApplier
{
    public static void Apply(Microsoft.UI.Xaml.FrameworkElement? root, AppPreferences preferences)
    {
        if (root is null) return;
        root.RequestedTheme = preferences.ThemeMode switch
        {
            "light" => Microsoft.UI.Xaml.ElementTheme.Light,
            "dark" => Microsoft.UI.Xaml.ElementTheme.Dark,
            _ => Microsoft.UI.Xaml.ElementTheme.Default,
        };
        var dark = preferences.ThemeMode switch
        {
            "dark" => true,
            "light" => false,
            _ => Microsoft.UI.Xaml.Application.Current.RequestedTheme == Microsoft.UI.Xaml.ApplicationTheme.Dark,
        };
        if (root is Microsoft.UI.Xaml.Controls.Panel panel)
        {
            panel.Background = preferences.PureBlack && dark
                ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black)
                : null;
        }
    }
}
