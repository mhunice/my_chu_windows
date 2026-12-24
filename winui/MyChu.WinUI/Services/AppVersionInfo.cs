using System.Reflection;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Services;

/// <summary>所有页面共用当前应用程序集中的版本，不从日志或固定字符串推断。</summary>
public static class AppVersionInfo
{
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var assembly = typeof(App).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            // SDK 可能附加 +commit；显示语义版本及预发布标记，去掉构建元数据。
            var match = Regex.Match(informational.Trim(),
                @"^v?(\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)(?:\+[0-9A-Za-z.-]+)?$");
            if (match.Success) return match.Groups[1].Value;
        }

        var version = assembly.GetName().Version;
        return version is not null && version.Build >= 0 ? version.ToString(3) : version?.ToString() ?? "未知";
    }
}
