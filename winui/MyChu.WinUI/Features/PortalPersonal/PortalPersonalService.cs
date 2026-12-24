using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Controls;

namespace MyChu_WinUI.Features.PortalPersonal;

/// <summary>
/// 个人数据（信息门户卡片）：通过共享 WebView2 的登录态在门户页面上下文内发起
/// 同源请求，流程对照 Flutter <c>PortalApiService</c>。
/// </summary>
public sealed class PortalPersonalService
{
    private const string PortalBase = "https://portal.chd.edu.cn";
    private const string PageCode = "grkj";

    private sealed record PortalRoute(string StudentType, string SiteRoute, string PersonalDataCardWid)
    {
        public static readonly PortalRoute Undergraduate = new("undergraduate", "stu", "8731199331630359");
        public static readonly PortalRoute Graduate = new("graduate", "yjs", "4973792429017263");

        public string PageBaseUrl => $"{PortalBase}/{SiteRoute}/index.html";
        public string LocalPageUrl => $"{PageBaseUrl}#/{PageCode}";
    }

    private sealed record PageContext(string? UserAccount, Dictionary<string, JsonElement> Cards)
    {
        public JsonElement Card(string cardId) =>
            Cards.TryGetValue(cardId, out var card)
                ? card
                : throw new PortalApiException("门户页面缺少必要卡片配置");

        public string CardWid(string cardId)
        {
            var card = Card(cardId);
            var wid = PortalPersonalParser.Text(card, "cardWid");
            if (wid.Length == 0) throw new PortalApiException("门户卡片缺少动态 WID");
            return wid;
        }
    }

    private sealed record PortalHttpResponse(int StatusCode, string Body, string ContentType);

    private PortalRoute? _route;
    private DateTimeOffset _cacheAt = DateTimeOffset.MinValue;
    private Dictionary<PortalInfoKind, PortalPersonalInfo>? _cached;
    private PageContext? _pageContext;
    private DateTimeOffset _pageContextAt = DateTimeOffset.MinValue;

    private static CultureInfo Invariant => CultureInfo.InvariantCulture;

    private static string RandomNumber() => Random.Shared.NextDouble().ToString(Invariant);

    private static string NowMilliseconds() =>
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(Invariant);

    /// <summary>打开门户页面，复用共享 WebView2 的统一身份会话。</summary>
    public async Task EnsurePageAsync(WebView2 webView, CancellationToken token)
    {
        var core = await Services.CampusWebViewBootstrap.EnsureAsync(webView);
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs args)
        {
            ready.TrySetResult(args.IsSuccess);
        }
        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(PortalBase + "/");
            try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(40), token); }
            catch (TimeoutException) { throw new PortalApiException("门户页面加载超时，请稍后重试。"); }
        }
        finally
        {
            core.NavigationCompleted -= Completed;
        }
    }

    public async Task<Dictionary<PortalInfoKind, PortalPersonalInfo>> FetchPersonalDataAsync(
        WebView2 webView, bool force, CancellationToken token)
    {
        if (!force && _cached is not null &&
            DateTimeOffset.UtcNow - _cacheAt < TimeSpan.FromSeconds(60))
        {
            return _cached;
        }
        try
        {
            return await FetchCoreAsync(webView, token);
        }
        catch (PortalAuthenticationException)
        {
            _pageContext = null;
            _cached = null;
            // 尝试通过门户页面刷新一次会话后重试。
            await RefreshPortalAsync(webView, token);
            return await FetchCoreAsync(webView, token);
        }
    }

    /// <summary>读取门户显示的姓名（首页问候用；失败返回空串）。</summary>
    public async Task<string> FetchDisplayNameAsync(WebView2 webView, CancellationToken token)
    {
        var identity = await FetchIdentityAsync(webView, token);
        return identity?.Name ?? string.Empty;
    }

    /// <summary>读取门户身份（姓名、学号、身份类型；失败返回 null）。</summary>
    public async Task<PortalPersonalParser.PortalIdentity?> FetchIdentityAsync(WebView2 webView, CancellationToken token)
    {
        try
        {
            await EnsurePageAsync(webView, token);
            var route = await ResolveRouteAsync(webView, token);
            await EnsurePageUrlAsync(webView, route, token);
            var timestamp = NowMilliseconds();
            var response = await RequestJsonAsync(webView, "GET", "/getLoginUser?_t=" + timestamp, null, null, token);
            return PortalPersonalParser.ParseIdentity(response);
        }
        catch
        {
            return null;
        }
    }

    private async Task RefreshPortalAsync(WebView2 webView, CancellationToken token)
    {
        try
        {
            var core = await Services.CampusWebViewBootstrap.EnsureAsync(webView);
            core.Navigate("https://portal.chd.edu.cn/login");
            await Task.Delay(1500, token);
        }
        catch
        {
        }
    }

    private async Task<Dictionary<PortalInfoKind, PortalPersonalInfo>> FetchCoreAsync(
        WebView2 webView, CancellationToken token)
    {
        var route = await ResolveRouteAsync(webView, token);
        await EnsurePageUrlAsync(webView, route, token);
        var pageContext = await BootstrapPageAsync(webView, route, token);
        var personalCard = pageContext.Card(PortalPersonalParser.PersonalDataCardId);
        var personalCardWid = route.PersonalDataCardWid;
        if (!System.Text.RegularExpressions.Regex.IsMatch(personalCardWid, "^[A-Za-z0-9_-]+$"))
            throw new PortalApiException("门户卡片配置格式异常");
        var personalUri = CardMethodPath(personalCardWid, PortalPersonalParser.PersonalDataCardId);
        await PrimePersonalCardAsync(webView, personalUri, personalCard, personalCardWid,
            pageContext.UserAccount, token);
        var seeds = await LoadPersonalSeedsAsync(webView, personalUri, personalCardWid,
            pageContext.UserAccount, token);
        if (seeds.Count == 0) throw new PortalAuthenticationException("门户个人数据会话需要刷新");
        var selected = PortalPersonalParser.SelectPersonalDataSeeds(seeds);

        var result = new Dictionary<PortalInfoKind, PortalPersonalInfo>();
        foreach (var (kind, seed) in selected)
        {
            if (!seed.NeedRetrieve)
            {
                result[kind] = PortalPersonalParser.PersonalInfoFromSeed(kind, seed);
                continue;
            }
            try
            {
                var body = new JsonObject
                {
                    ["cardId"] = PortalPersonalParser.PersonalDataCardId,
                    ["cardWid"] = personalCardWid,
                    ["method"] = "getPersonalDataDetail",
                    ["param"] = new JsonObject
                    {
                        ["wid"] = seed.Id,
                        ["extraInfo"] = seed.ExtraInfo.ValueKind == JsonValueKind.Null
                            ? null
                            : JsonNode.Parse(seed.ExtraInfo.GetRawText()),
                        ["lang"] = "zh_CN",
                        ["platformType"] = 0,
                    },
                    ["n"] = RandomNumber(),
                };
                var response = await RequestJsonAsync(webView, "POST", personalUri, body, null, token);
                result[kind] = PortalPersonalParser.ParsePersonalInfo(response, kind);
            }
            catch (PortalAuthenticationException)
            {
                throw;
            }
            catch (PortalApiException)
            {
                result[kind] = PortalPersonalParser.PersonalInfoFromSeed(kind, seed);
            }
        }

        try
        {
            var taskCard = pageContext.Card(PortalPersonalParser.TaskCardId);
            var taskCardWid = PortalPersonalParser.Text(taskCard, "cardWid");
            if (taskCardWid.Length > 0)
            {
                var taskCardUri = CardMethodPath(taskCardWid, PortalPersonalParser.TaskCardId);
                var configBody = new JsonObject
                {
                    ["cardWid"] = taskCardWid,
                    ["cardId"] = PortalPersonalParser.TaskCardId,
                    ["method"] = "getConfig",
                    ["param"] = new JsonObject
                    {
                        ["_t"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        ["lang"] = "zh_CN",
                        ["platformType"] = 0,
                    },
                    ["n"] = RandomNumber(),
                };
                var configResponse = await RequestJsonAsync(webView, "POST", taskCardUri, configBody, null, token);
                var taskCenterWid = PortalPersonalParser.ParseTaskCenterCardWid(configResponse);
                var taskCenterUri = CardMethodPath(taskCenterWid, PortalPersonalParser.TaskCenterCardId);
                var renderBody = new JsonObject
                {
                    ["cardWid"] = taskCenterWid,
                    ["cardId"] = PortalPersonalParser.TaskCenterCardId,
                    ["method"] = "render",
                    ["param"] = new JsonObject { ["lang"] = "zh_CN", ["platformType"] = 0 },
                    ["n"] = RandomNumber(),
                };
                var renderResponse = await RequestJsonAsync(webView, "POST", taskCenterUri, renderBody, null, token);
                result[PortalInfoKind.TaskCenter] =
                    PortalPersonalParser.ParseTaskCenterSummary(renderResponse);
            }
        }
        catch
        {
            // 任务中心为可选卡片，失败不影响其余个人数据。
        }

        _cached = result;
        _cacheAt = DateTimeOffset.UtcNow;
        return result;
    }

    private async Task<PortalRoute> ResolveRouteAsync(WebView2 webView, CancellationToken token)
    {
        if (_route is not null) return _route;
        var timestamp = NowMilliseconds();
        var response = await RequestJsonAsync(webView, "GET", "/getLoginUser?_t=" + timestamp, null, null, token);
        var identity = PortalPersonalParser.ParseIdentity(response);
        if (identity.Uid.Length == 0)
            throw new PortalApiException("暂时无法识别学生身份，请重新登录后重试。");
        var route = identity.Identity.Contains("研究生", StringComparison.Ordinal)
            ? PortalRoute.Graduate
            : PortalRoute.Undergraduate;
        _route = route;
        return route;
    }

    private async Task EnsurePageUrlAsync(WebView2 webView, PortalRoute route, CancellationToken token)
    {
        if (webView.CoreWebView2 is { } core && core.Source is { } source &&
            Uri.TryCreate(source, UriKind.Absolute, out var current) &&
            current.AbsoluteUri.StartsWith(route.PageBaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        if (webView.CoreWebView2 is not { } browser) return;
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs args)
            => ready.TrySetResult(args.IsSuccess);
        browser.NavigationCompleted += Completed;
        try
        {
            browser.Navigate(route.LocalPageUrl);
            try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(40), token); }
            catch (TimeoutException) { throw new PortalApiException("门户页面加载超时，请稍后重试。"); }
        }
        finally
        {
            browser.NavigationCompleted -= Completed;
        }
    }

    private async Task<PageContext> BootstrapPageAsync(WebView2 webView, PortalRoute route, CancellationToken token)
    {
        if (_pageContext is not null && DateTimeOffset.UtcNow - _pageContextAt < TimeSpan.FromMinutes(5))
            return _pageContext;
        var userAccount = await GetUserAccountAsync(webView, token);
        var timestamp = NowMilliseconds();
        await WarmUpAsync(webView, "GET",
            "/getUserPermissionRouters?_t=" + timestamp + "&langCountry=zh_CN", null, token);
        if (!string.IsNullOrEmpty(userAccount))
        {
            await WarmUpAsync(webView, "POST", "/queryUserSiteWitching",
                new JsonObject { ["userAccount"] = userAccount, ["n"] = RandomNumber() }, token);
        }
        await WarmUpAsync(webView, "GET", "/getLoginUserAndGuest?_t=" + timestamp, null, token);
        var localPageUrl = route.LocalPageUrl;
        var encodedLocal = Uri.EscapeDataString(localPageUrl);
        var pageViewPath = "/getPageView?_t=" + timestamp + "&pageCode=" + PageCode +
                           "&originalUrl=" + Uri.EscapeDataString(encodedLocal) + "&lang=zh_CN";
        var headers = new Dictionary<string, string> { ["localPageUrl"] = encodedLocal };
        var pageView = await RequestJsonAsync(webView, "GET", pageViewPath, null, headers, token);
        var cards = PortalPersonalParser.ParsePageCards(pageView);
        var context = new PageContext(userAccount, cards);
        _pageContext = context;
        _pageContextAt = DateTimeOffset.UtcNow;
        return context;
    }

    private async Task WarmUpAsync(WebView2 webView, string method, string path, JsonNode? body,
        CancellationToken token)
    {
        try
        {
            await RequestJsonAsync(webView, method, path, body, null, token);
        }
        catch (PortalAuthenticationException)
        {
            throw;
        }
        catch (PortalApiException)
        {
            // 预热失败不阻断
        }
    }

    private async Task<string?> GetUserAccountAsync(WebView2 webView, CancellationToken token)
    {
        var timestamp = NowMilliseconds();
        var response = await RequestJsonAsync(webView, "GET", "/getLoginUser?_t=" + timestamp, null, null, token);
        var identity = PortalPersonalParser.ParseIdentity(response);
        return identity.Uid.Length > 0 ? identity.Uid : null;
    }

    private async Task PrimePersonalCardAsync(WebView2 webView, string personalUri, JsonElement personalCard,
        string personalCardWid, string? userAccount, CancellationToken token)
    {
        try
        {
            var render = BuildCardContextBody(personalCard, personalCardWid, "renderData",
                new JsonObject { ["lang"] = "zh_CN", ["platformType"] = 0 });
            var configuredParam = new JsonObject { ["lang"] = "zh_CN", ["platformType"] = 0 };
            if (!string.IsNullOrEmpty(userAccount)) configuredParam["userAccount"] = userAccount;
            var configured = BuildCardContextBody(personalCard, personalCardWid, "configuredData",
                configuredParam);
            await Task.WhenAll(
                RequestJsonAsync(webView, "POST", personalUri, render, null, token),
                RequestJsonAsync(webView, "POST", personalUri, configured, null, token));
        }
        catch (PortalAuthenticationException)
        {
            throw;
        }
        catch
        {
            // 初始化失败仍可尝试读取列表（兼容旧部署）。
        }
    }

    private static JsonObject BuildCardContextBody(JsonElement personalCard, string personalCardWid,
        string method, JsonObject param)
    {
        var body = new JsonObject();
        if (personalCard.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in personalCard.EnumerateObject())
            {
                try { body[property.Name] = JsonNode.Parse(property.Value.GetRawText()); }
                catch { }
            }
        }
        body["cardId"] = PortalPersonalParser.PersonalDataCardId;
        body["cardWid"] = personalCardWid;
        body["method"] = method;
        body["param"] = param;
        body["n"] = RandomNumber();
        return body;
    }

    private async Task<List<PortalPersonalDataSeed>> LoadPersonalSeedsAsync(WebView2 webView, string personalUri,
        string personalCardWid, string? userAccount, CancellationToken token)
    {
        try
        {
            var body = new JsonObject
            {
                ["cardId"] = PortalPersonalParser.PersonalDataCardId,
                ["cardWid"] = personalCardWid,
                ["method"] = "getPersonalDataList",
                ["param"] = new JsonObject { ["lang"] = "zh_CN", ["platformType"] = 0 },
                ["n"] = RandomNumber(),
            };
            var response = await RequestJsonAsync(webView, "POST", personalUri, body, null, token);
            var seeds = PortalPersonalParser.ParsePersonalSeeds(response);
            if (seeds.Count > 0) return seeds;
        }
        catch (PortalAuthenticationException)
        {
            throw;
        }
        catch (PortalApiException)
        {
        }
        var pageContext = await BootstrapPageAsync(webView, _route ?? PortalRoute.Undergraduate, token);
        var personalCard = pageContext.Card(PortalPersonalParser.PersonalDataCardId);
        await PrimePersonalCardAsync(webView, personalUri, personalCard, personalCardWid, userAccount, token);
        var body2 = new JsonObject
        {
            ["cardId"] = PortalPersonalParser.PersonalDataCardId,
            ["cardWid"] = personalCardWid,
            ["method"] = "getPersonalDataList",
            ["param"] = new JsonObject { ["lang"] = "zh_CN", ["platformType"] = 0 },
            ["n"] = RandomNumber(),
        };
        var response2 = await RequestJsonAsync(webView, "POST", personalUri, body2, null, token);
        return PortalPersonalParser.ParsePersonalSeeds(response2);
    }

    private static string CardMethodPath(string cardWid, string cardId) =>
        "/execCardMethod/" + Uri.EscapeDataString(cardWid) + "/" + Uri.EscapeDataString(cardId);

    private async Task<JsonElement> RequestJsonAsync(WebView2 webView, string method, string path,
        JsonNode? body, Dictionary<string, string>? extraHeaders, CancellationToken token)
    {
        var response = await SendAsync(webView, method, path, body, extraHeaders, token);
        JsonDocument? decoded = null;
        if (method == "GET" && response.StatusCode == 200)
        {
            PortalPersonalParser.DecodeJsonObjectText(response.Body, out decoded);
            if (decoded is null)
            {
                await Task.Delay(500, token);
                response = await SendAsync(webView, method, path, body, extraHeaders, token);
                PortalPersonalParser.DecodeJsonObjectText(response.Body, out decoded);
            }
        }
        else
        {
            PortalPersonalParser.DecodeJsonObjectText(response.Body, out decoded);
        }
        if (response.StatusCode is 401 or 403 || (response.StatusCode >= 300 && response.StatusCode < 400))
            throw new PortalAuthenticationException();
        if (response.StatusCode != 200)
            throw new PortalApiException($"门户服务返回 HTTP {response.StatusCode}");
        if (decoded is null)
        {
            if (PortalPersonalParser.LooksLikeAuthenticationPage(response.Body))
                throw new PortalAuthenticationException("门户会话需要刷新");
            throw new PortalApiException("门户服务返回了无法识别的数据");
        }
        using (decoded)
        {
            PortalPersonalParser.ThrowIfFailed(decoded.RootElement);
            return decoded.RootElement.Clone();
        }
    }

    private async Task<PortalHttpResponse> SendAsync(WebView2 webView, string method, string path,
        JsonNode? body, Dictionary<string, string>? extraHeaders, CancellationToken token)
    {
        var core = await Services.CampusWebViewBootstrap.EnsureAsync(webView);
        var bodyText = body?.ToJsonString() ?? "null";
        var headersJson = JsonSerializer.Serialize(extraHeaders ?? new Dictionary<string, string>());
        var script = $$"""
(() => {
  const xhr = new XMLHttpRequest();
  try {
    xhr.open('{{method}}', {{JsonSerializer.Serialize(path)}}, false);
    xhr.setRequestHeader('Accept', 'application/json, text/plain, */*');
    xhr.setRequestHeader('Accept-Language', 'zh-CN,zh;q=0.9');
    xhr.setRequestHeader('X-Requested-With', 'XMLHttpRequest');
    if ('{{method}}' !== 'GET') xhr.setRequestHeader('Content-Type', 'application/json;charset=UTF-8');
    const extra = {{headersJson}};
    for (const key in extra) { try { xhr.setRequestHeader(key, extra[key]); } catch (e) {} }
    xhr.send({{JsonSerializer.Serialize(bodyText)}} === 'null' ? null : {{JsonSerializer.Serialize(bodyText)}});
    return JSON.stringify({ status: xhr.status, body: String(xhr.responseText || ''), contentType: xhr.getResponseHeader('Content-Type') || '' });
  } catch (error) {
    return JSON.stringify({ status: -1, body: String(error), contentType: '' });
  }
})()
""";
        var raw = await core.ExecuteScriptAsync(script);
        var inner = raw;
        if (inner.StartsWith('"'))
        {
            inner = JsonSerializer.Deserialize<string>(inner) ?? "";
        }
        if (inner.Length == 0 || inner == "null")
            throw new PortalApiException("门户请求未返回结果，请稍后重试。");
        using var document = JsonDocument.Parse(inner);
        var status = document.RootElement.TryGetProperty("status", out var s) ? s.GetInt32() : -1;
        var text = document.RootElement.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        var contentType = document.RootElement.TryGetProperty("contentType", out var c) ? c.GetString() ?? "" : "";
        if (status == -1)
        {
            if (PortalPersonalParser.LooksLikeAuthenticationPage(text))
                throw new PortalAuthenticationException("门户会话需要刷新");
            throw new PortalApiException("门户请求失败：" + text);
        }
        if (contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase) || text.TrimStart().StartsWith('<'))
        {
            if (PortalPersonalParser.LooksLikeAuthenticationPage(text))
                throw new PortalAuthenticationException("门户会话需要刷新");
        }
        return new PortalHttpResponse(status, text, contentType);
    }
}
