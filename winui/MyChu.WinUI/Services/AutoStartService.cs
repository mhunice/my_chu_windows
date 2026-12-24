using Microsoft.Win32;
using Windows.ApplicationModel;

namespace MyChu_WinUI.Services;

/// <summary>
/// 登录 Windows 后自动启动。通知由应用内 ReminderEngine 调度，应用必须处于运行状态
/// 才能弹出，因此：MSIX 安装版走清单里的 StartupTask（任务 ID: MyChuAutoStart），
/// 未打包 exe 走 HKCU Run 项。
/// </summary>
public static class AutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MyCHU";
    private const string TaskId = "MyChuAutoStart";
    private static readonly string? ExecutablePath = Environment.ProcessPath;

    private static StartupTask? TryGetStartupTask()
    {
        try
        {
            return StartupTask.GetAsync(TaskId).AsTask().GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    public static bool IsEnabled()
    {
        var task = TryGetStartupTask();
        if (task is not null)
        {
            return task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>返回是否成功以及提示；系统设置中已被用户禁用时无法由程序重新启用。</summary>
    public static async Task<(bool Ok, string? Message)> SetEnabledAsync(bool enabled)
    {
        var task = TryGetStartupTask();
        if (task is not null)
        {
            try
            {
                if (enabled)
                {
                    var state = await task.RequestEnableAsync();
                    if (state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy)
                    {
                        return (true, null);
                    }
                    return (false, "开机自启动已在系统设置中被关闭，请在 设置 → 应用 → 启动 中重新打开“MyCHU”");
                }
                task.Disable();
                return (true, null);
            }
            catch
            {
                return (false, "未能修改开机自启动设置");
            }
        }
        try
        {
            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(ExecutablePath)) return (false, "未能获取程序路径");
                using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
                key?.SetValue(ValueName, $"\"{ExecutablePath}\" --background");
            }
            else
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return (true, null);
        }
        catch
        {
            return (false, "未能写入开机自启动设置，请检查权限后重试");
        }
    }
}
