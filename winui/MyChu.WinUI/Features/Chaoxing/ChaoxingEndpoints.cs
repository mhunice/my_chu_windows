using System.Text;

namespace MyChu_WinUI.Features.Chaoxing;

/// <summary>学习通官方域名与允许边界（对照 Flutter ChaoxingEndpoints）。</summary>
public static class ChaoxingEndpoints
{
    public const string FeatureId = "feature.chaoxing";

    public static readonly Uri Courses =
        new("https://mooc1-api.chaoxing.com/mycourse/backclazzdata?view=json");

    public static readonly Uri Assignments =
        new("https://mooc1-api.chaoxing.com/mooc-ans/work/stu-work");

    public static readonly Uri Exams =
        new("https://mooc1-api.chaoxing.com/exam-ans/exam/phone/examcode");

    public static readonly Uri Notices =
        new("https://notice.chaoxing.com/pc/notice/getNoticeList");

    public static readonly Uri Profile = new("https://i.chaoxing.com/base");

    public static readonly Uri Login =
        new("https://passport2.chaoxing.com/login?newversion=true&refer=https%3A%2F%2Fi.chaoxing.com%2F");

    public static Uri NoticeDetail(string id) =>
        new($"https://notice.chaoxing.com/pc/notice/{Uri.EscapeDataString(id)}/getNoticeDetail?sendTag=0");

    public static readonly IReadOnlyList<Uri> CookieHarvestUris =
    [
        Login,
        new Uri("https://i.chaoxing.com/"),
        Courses,
        Assignments,
        Exams,
        Notices,
        new Uri("https://mooc1.chaoxing.com/"),
    ];

    private static readonly Dictionary<string, string[]> ApiPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mooc1-api.chaoxing.com"] = ["/mycourse/backclazzdata", "/mooc-ans/work", "/exam-ans/exam/phone"],
        ["mooc1.chaoxing.com"] = ["/mooc2-ans/mycourse", "/mycourse", "/mooc-ans/work", "/exam-ans/exam/phone"],
        ["notice.chaoxing.com"] = ["/pc/notice"],
        ["i.chaoxing.com"] = ["/base"],
    };

    public static bool AllowsApiUri(Uri uri)
    {
        if (!IsHttpsWithoutUserInfo(uri)) return false;
        if (!ApiPaths.TryGetValue(uri.Host.ToLowerInvariant(), out var prefixes)) return false;
        var path = uri.AbsolutePath;
        return prefixes.Any(prefix =>
            path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal));
    }

    public static bool AllowsDetailUri(Uri uri)
    {
        if (!IsHttpsWithoutUserInfo(uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        return host == "chaoxing.com" || host.EndsWith(".chaoxing.com", StringComparison.Ordinal);
    }

    private static bool IsHttpsWithoutUserInfo(Uri uri) =>
        uri.Scheme == "https" && uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo) &&
        !string.IsNullOrEmpty(uri.Host);

    public static string BuildQuery(IEnumerable<(string Key, string? Value)> parameters)
    {
        var builder = new StringBuilder();
        foreach (var (key, value) in parameters)
        {
            if (value is null) continue;
            if (builder.Length > 0) builder.Append('&');
            builder.Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        }
        return builder.ToString();
    }
}
