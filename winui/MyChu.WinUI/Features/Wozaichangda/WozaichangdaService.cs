using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.Wozaichangda;

public sealed record WozaichangdaApp(
    string Name, string Icon, string Page, string Path, string Id, string AppType);

public sealed record WozaichangdaCategory(string Name, IReadOnlyList<WozaichangdaApp> Apps);

public sealed class WozaichangdaException : Exception
{
    public WozaichangdaException(string message) : base(message)
    {
    }
}

public sealed class WozaichangdaAuthException : Exception
{
    public WozaichangdaAuthException() : base("统一身份认证登录状态已失效，请重新登录后重试。")
    {
    }
}

/// <summary>Port of wozaichangda_service.dart (gwwzxy campusApp session, POST getHomeApps).</summary>
public sealed class WozaichangdaService
{
    private const string CampusAppBase = "https://gwwzxy.chd.edu.cn";
    private const string HomeAppsUrl = CampusAppBase + "/basicinfo/mobile/home/getHomeApps?env=0";
    private const string CasLoginUrl =
        "https://ids.chd.edu.cn/authserver/login?service=" +
        "https%3A%2F%2Fgwwzxy.chd.edu.cn%2Fbasicinfo%2Fmobile%2Flogin%2FcasLogin%3FopenId%3D%26unionId%3D";

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<IReadOnlyList<WozaichangdaCategory>> FetchAppsAsync(
        WebView2 webView, CancellationToken token)
    {
        var cookie = await EnsureSessionAsync(webView, token);
        var body = await PostHomeAppsAsync(cookie, token);
        return ParseApps(body);
    }

    private async Task<string> EnsureSessionAsync(WebView2 webView, CancellationToken token)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        // First try the cookies already captured in the shared profile.
        await WebViewSessionStore.CaptureAsync(core, [
            "https://gwwzxy.chd.edu.cn",
            "https://ids.chd.edu.cn",
        ]);
        var existing = WebViewSessionStore.CookieHeader(new Uri(HomeAppsUrl));
        if (!string.IsNullOrEmpty(existing) && existing.Contains("JWSESSION", StringComparison.OrdinalIgnoreCase))
        {
            return existing;
        }

        await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core, token);
        var landed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            try
            {
                if (args.IsSuccess && Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) &&
                    uri.Host == "gwwzxy.chd.edu.cn")
                {
                    landed.TrySetResult(true);
                }
            }
            catch { }
        }
        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(CasLoginUrl);
            try { await landed.Task.WaitAsync(TimeSpan.FromSeconds(40), token); }
            catch (TimeoutException) { throw new WozaichangdaAuthException(); }
        }
        finally { core.NavigationCompleted -= Completed; }

        await WebViewSessionStore.CaptureAsync(core, ["https://gwwzxy.chd.edu.cn"]);
        var header = WebViewSessionStore.CookieHeader(new Uri(HomeAppsUrl));
        if (string.IsNullOrEmpty(header))
            throw new WozaichangdaAuthException();
        return header;
    }

    private static async Task<string> PostHomeAppsAsync(string cookieHeader, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, HomeAppsUrl)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
        request.Headers.TryAddWithoutValidation("Origin", CampusAppBase);
        request.Headers.TryAddWithoutValidation("Referer",
            CampusAppBase + "/h5/mobile/basicinfo/index/home/homeStudent");
        request.Headers.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/147.0.0.0 Safari/537.36");
        request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        var jwsession = ExtractCookie(cookieHeader, "JWSESSION");
        if (!string.IsNullOrEmpty(jwsession))
            request.Headers.TryAddWithoutValidation("JWSESSION", jwsession);

        using var response = await Client.SendAsync(request, token);
        var body = await response.Content.ReadAsStringAsync(token);
        if ((int)response.StatusCode != 200)
            throw new WozaichangdaException($"请求失败（HTTP {(int)response.StatusCode}）");
        return body;
    }

    private static string? ExtractCookie(string cookieHeader, string name)
    {
        foreach (var part in cookieHeader.Split(';'))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
                return trimmed[(name.Length + 1)..];
        }
        return null;
    }

    public static IReadOnlyList<WozaichangdaCategory> ParseApps(string body)
    {
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(body);
            root = document.RootElement.Clone();
        }
        catch (JsonException error)
        {
            throw new WozaichangdaException($"响应不是有效 JSON：{error.Message}");
        }
        if (root.ValueKind != JsonValueKind.Object)
            throw new WozaichangdaException("响应根节点不是对象");
        var code = root.TryGetProperty("code", out var codeValue) ? codeValue.GetRawText() : "null";
        if (code != "0" && code != "\"0\"")
        {
            if (code is "401" or "403" or "103" or "\"401\"" or "\"403\"" or "\"103\"" ||
                (root.TryGetProperty("msg", out var msg) && msg.ValueKind == JsonValueKind.String &&
                 (msg.GetString() ?? "").Contains("未登录", StringComparison.Ordinal) ||
                 msg.ValueKind == JsonValueKind.String && (msg.GetString() ?? "").Contains("登录失效", StringComparison.Ordinal)))
            {
                throw new WozaichangdaAuthException();
            }
            throw new WozaichangdaException($"API 返回错误：{code}");
        }

        if (!root.TryGetProperty("data", out var data))
            throw new WozaichangdaException("响应缺少有效 data");
        JsonElement rawHome;
        if (data.ValueKind == JsonValueKind.Array)
        {
            rawHome = data;
        }
        else if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("home", out var home))
        {
            rawHome = home;
        }
        else
        {
            throw new WozaichangdaException("响应缺少有效 data");
        }
        if (rawHome.ValueKind == JsonValueKind.Null) return [];
        if (rawHome.ValueKind != JsonValueKind.Array)
            throw new WozaichangdaException("data.home 不是数组");

        var categories = new List<WozaichangdaCategory>();
        foreach (var raw in rawHome.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object)
                throw new WozaichangdaException("分类不是对象");
            if (!raw.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array)
                throw new WozaichangdaException("分类缺少 apps 数组");
            var list = new List<WozaichangdaApp>();
            foreach (var app in apps.EnumerateArray())
            {
                if (app.ValueKind != JsonValueKind.Object)
                    throw new WozaichangdaException("应用不是对象");
                list.Add(new WozaichangdaApp(
                    StringValue(app, "name"),
                    StringValue(app, "icon"),
                    StringValue(app, "page"),
                    StringValue(app, "path"),
                    StringValue(app, "id"),
                    StringValue(app, "appType")));
            }
            categories.Add(new WozaichangdaCategory(StringValue(raw, "name"), list));
        }
        return categories;
    }

    private static string StringValue(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>Port of WozaichangdaService.resolveAppUri.</summary>
    public static Uri? ResolveAppUri(WozaichangdaApp app)
    {
        var target = (app.Page.Length > 0 ? app.Page : app.Path).Trim();
        if (target.Length == 0) return null;
        // Dart: Uri.tryParse(target); if hasScheme return it. Only treat as
        // absolute when a scheme is really present; relative targets go through
        // the campus-app base resolution below.
        if (target.Contains("://", StringComparison.Ordinal) &&
            Uri.TryCreate(target, UriKind.Absolute, out var parsed))
        {
            return parsed;
        }
        if (target.StartsWith("//", StringComparison.Ordinal))
            return new Uri("https:" + target);
        const string origin = CampusAppBase;
        const string routeBase = CampusAppBase + "/h5/mobile/basicinfo/index";
        if (target.StartsWith('/'))
        {
            if (target.StartsWith("/h5/", StringComparison.Ordinal) ||
                target.StartsWith("/basicinfo/", StringComparison.Ordinal))
                return new Uri(origin + target);
            return new Uri(routeBase + target);
        }
        if (target.StartsWith("h5/", StringComparison.Ordinal) ||
            target.StartsWith("basicinfo/", StringComparison.Ordinal))
            return new Uri(origin + "/" + target);
        return new Uri(routeBase + "/" + target);
    }
}
