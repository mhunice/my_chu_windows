using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.ClassroomUsage;

public sealed class RoomUsageAuthenticationException : Exception
{
    public RoomUsageAuthenticationException()
        : base("教室平台登录状态已失效，请重新登录后重试。")
    {
    }
}

public sealed class RoomUsageApiException : Exception
{
    public RoomUsageApiException(string message) : base(message)
    {
    }
}

/// <summary>roomis-api OIDC Bearer session. Token acquired through the shared WebView2 profile.</summary>
public sealed class RoomisSessionService
{
    private const string AuthBase = "https://identity.chd.edu.cn/auth/realms/chd";
    private const string ClientId = "roomis-h5";
    private const string RedirectUri = "https://roomis-mobile.chd.edu.cn/login/identity";
    private const string ConversionUri = "https://roomis.chd.edu.cn/identity/tokens";
    private const string TokenUri = AuthBase + "/protocol/openid-connect/token";
    private const string ApiBase = "https://roomis-api.chd.edu.cn";

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private string? _token;
    private DateTimeOffset _tokenAt;

    public bool HasToken => _token is not null && DateTimeOffset.Now - _tokenAt < TimeSpan.FromMinutes(25);

    public Uri LocationsUri => new(ApiBase + "/api/user/locations");

    public Uri SearchSpacesUri(
        string date,
        string beginTime,
        string endTime,
        string buildingId,
        RoomUsageStatus? statusFilter,
        string keyword,
        int pageSize,
        int pageIndex)
    {
        var parameters = new List<string>
        {
            "pageIndex=" + pageIndex,
            "pageSize=" + pageSize,
        };
        var trimmedKeyword = keyword.Trim();
        if (trimmedKeyword.Length > 0)
        {
            parameters.Add("keyWord=" + Uri.EscapeDataString(trimmedKeyword));
        }
        else
        {
            parameters.Add("buildingId=" + (string.IsNullOrEmpty(buildingId) ? "0" : buildingId));
            parameters.Add("date=" + Uri.EscapeDataString(date));
            parameters.Add("beginTime=" + Uri.EscapeDataString(beginTime));
            parameters.Add("endTime=" + Uri.EscapeDataString(endTime));
            if (statusFilter == RoomUsageStatus.Free)
                parameters.Add("spaceUseStatus=FREE");
            else if (statusFilter == RoomUsageStatus.Occupied)
                parameters.Add("spaceUseStatus=OCCUPIED");
        }
        return new Uri(ApiBase + "/api/spaces/search?" + string.Join("&", parameters));
    }

    public Uri SpaceEventsUri(string spaceId, string startDate, string endDate) =>
        new(ApiBase + "/api/booking/spaces/" + Uri.EscapeDataString(spaceId) +
            "/events?startDate=" + Uri.EscapeDataString(startDate) +
            "&endDate=" + Uri.EscapeDataString(endDate));

    /// <summary>Drives the OIDC code flow in the shared WebView2 profile. Requires a valid CAS session.</summary>
    public async Task<bool> AcquireTokenAsync(WebView2 webView, CancellationToken token)
    {
        if (HasToken) return true;
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core, token);
        await WebViewSessionStore.CaptureAsync(core, WebViewSessionStore.CampusAuthOrigins);

        var state = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(18));
        var authUri = $"{AuthBase}/protocol/openid-connect/auth?client_id={ClientId}" +
                      $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
                      "&response_type=code&scope=openid&state=" + state;

        var callbackQuery = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            try
            {
                if (Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) &&
                    uri.Host == "roomis-mobile.chd.edu.cn" &&
                    uri.AbsolutePath == "/login/identity")
                {
                    callbackQuery.TrySetResult(uri.Query);
                }
            }
            catch { }
        }

        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(authUri);
            string? query;
            try
            {
                query = await callbackQuery.Task.WaitAsync(TimeSpan.FromSeconds(40), token);
            }
            catch (TimeoutException) { return false; }
            if (query is null) return false;

            var parameters = System.Web.HttpUtility.ParseQueryString(query);
            var code = parameters["code"];
            var returnedState = parameters["state"];
            if (string.IsNullOrEmpty(code) || returnedState != state) return false;

            var identityToken = await ExchangeCodeAsync(code, token);
            if (string.IsNullOrEmpty(identityToken)) return false;

            return await ConvertTokenAsync(identityToken, token);
        }
        finally
        {
            core.NavigationCompleted -= Completed;
        }
    }

    private async Task<string?> ExchangeCodeAsync(string code, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUri)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = ClientId,
                ["redirect_uri"] = RedirectUri,
                ["code"] = code,
            }),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        try
        {
            using var response = await Client.SendAsync(request, token);
            if (!response.IsSuccessStatusCode) return null;
            var body = await response.Content.ReadAsStringAsync(token);
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("access_token", out var value)
                ? value.GetString() : null;
        }
        catch { return null; }
    }

    private async Task<bool> ConvertTokenAsync(string identityToken, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ConversionUri);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + identityToken);
        try
        {
            using var response = await Client.SendAsync(request, token);
            if (!response.IsSuccessStatusCode) return false;
            var body = await response.Content.ReadAsStringAsync(token);
            using var document = JsonDocument.Parse(body);
            var service = document.RootElement.TryGetProperty("access_token", out var value)
                ? value.GetString() : null;
            if (string.IsNullOrEmpty(service)) return false;
            _token = service;
            _tokenAt = DateTimeOffset.Now;
            return true;
        }
        catch { return false; }
    }

    /// <summary>Read-only GET against roomis-api; maps 401/403 to the original auth failure.</summary>
    public async Task<string> GetTextAsync(Uri uri, WebView2 webView, string label, CancellationToken token)
    {
        if (!await EnsureTokenAsync(webView, token))
            throw new RoomUsageAuthenticationException();
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _token);
        string body;
        int status;
        try
        {
            using var response = await Client.SendAsync(request, token);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(token);
        }
        catch (HttpRequestException)
        {
            throw new RoomUsageApiException($"网络异常，{label}暂时无法加载，请稍后重试。");
        }
        if (status == 401 || status == 403 ||
            body.Contains("openid-connect", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("authserver", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("统一身份认证", StringComparison.Ordinal) ||
            body.Contains("login", StringComparison.OrdinalIgnoreCase))
        {
            if (status == 401 || status == 403) _token = null;
            throw new RoomUsageAuthenticationException();
        }
        if (status != 200)
            throw new RoomUsageApiException($"{label}失败（HTTP {status}）");
        return body;
    }

    private async Task<bool> EnsureTokenAsync(WebView2 webView, CancellationToken token)
    {
        if (HasToken) return true;
        return await AcquireTokenAsync(webView, token);
    }

    public void Invalidate() => _token = null;
}
