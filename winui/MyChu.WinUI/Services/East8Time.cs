using System.Globalization;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Services;

/// <summary>东八区时间工具：与原版一样把无时区时间视为东八区墙上时间。</summary>
public static class East8Time
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    private static readonly Regex TimeZoneSuffix = new(
        @"[+-]\d{2}:?\d{2}$", RegexOptions.Compiled);

    /// <summary>当前东八区墙上时间（Kind 为 Unspecified）。</summary>
    public static DateTime NowWall => DateTimeOffset.UtcNow.ToOffset(Offset).DateTime;

    /// <summary>当前 UTC 时刻。</summary>
    public static DateTimeOffset NowInstant => DateTimeOffset.UtcNow;

    /// <summary>东八区墙上时间 → UTC 时刻。</summary>
    public static DateTimeOffset ToInstant(DateTime east8WallClock) =>
        new(DateTime.SpecifyKind(east8WallClock, DateTimeKind.Unspecified), Offset);

    /// <summary>
    /// 解析时间文本：带 Z 或 ±hh:mm 偏移的按该偏移转东八区墙上时间，
    /// 否则按东八区墙上时间原样返回（对照原版 parseEast8）。
    /// </summary>
    public static DateTime? Parse(string? value)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length == 0) return null;
        if (text.EndsWith('Z') || text.EndsWith('z') || TimeZoneSuffix.IsMatch(text))
        {
            if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dto))
                return dto.ToOffset(Offset).DateTime;
            return null;
        }
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified);
        return null;
    }
}
