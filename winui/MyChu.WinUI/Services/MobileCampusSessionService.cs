using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyChu_WinUI.Services;

public sealed class MobileCampusAuthException : Exception
{
    public MobileCampusAuthException(string message = "移动校园登录状态已失效，请重新登录后重试。")
        : base(message)
    {
    }
}

public sealed class MobileCampusApiException : Exception
{
    public MobileCampusApiException(string message) : base(message)
    {
    }
}

/// <summary>
/// Port of the mobile-campus session bootstrap: unified-identity mobile
/// authorization → WMA login → SDK verify → skipLogin, producing the business
/// `token` header. The business APIs do not rely on cookies.
/// </summary>
public sealed class MobileCampusSessionService
{
    private const string MobileCampusBase = "https://app.chd.edu.cn";
    private const int SchoolId = 138;
    private const string SdkAppKey = "86fe3650";
    private const string MessageBase = MobileCampusBase + "/newsCampus/message";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string? _cachedToken;
    private static readonly string TokenPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU",
        "mobile-campus-token.txt");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    public static async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(_cachedToken)) return _cachedToken!;
            _cachedToken = await ReadStoredTokenAsync();
            if (!string.IsNullOrWhiteSpace(_cachedToken))
            {
                return _cachedToken!;
            }
            _cachedToken = await ExchangeAsync(cancellationToken);
            await WriteStoredTokenAsync(_cachedToken);
            return _cachedToken;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static void Invalidate()
    {
        _cachedToken = null;
        try
        {
            if (File.Exists(TokenPath)) File.Delete(TokenPath);
        }
        catch
        {
        }
    }

    private static async Task<string?> ReadStoredTokenAsync()
    {
        try
        {
            if (!File.Exists(TokenPath)) return null;
            var text = (await File.ReadAllTextAsync(TokenPath)).Trim();
            return text.Length > 0 ? text : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task WriteStoredTokenAsync(string token)
    {
        try
        {
            var directory = Path.GetDirectoryName(TokenPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(TokenPath, token);
        }
        catch
        {
        }
    }

    private static async Task<string> ExchangeAsync(CancellationToken cancellationToken)
    {
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            CookieContainer = BuildAuthCookieContainer(),
            UseCookies = true,
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/139.0 Mobile Safari/537.36 lantuMobilecampus lantuMC");
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "X-Requested-With", "com.lantu.MobileCampus.chd");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "file://");
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Accept", "application/json, text/plain, */*");
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Accept-Language", "zh-CN,zh;q=0.9");

        // 1. Unified-identity mobile authorization; the final URL carries the
        // mobile_code in the query or a fragment.
        var callbackUrl = $"https://ids.chd.edu.cn/authserver/mobile/callback?appId=963450004020658176";
        var loginUrl = "https://ids.chd.edu.cn/authserver/login?service=" +
                       Uri.EscapeDataString(callbackUrl) + "&login_type=mobileLogin";
        using (var authResponse = await client.GetAsync(loginUrl, cancellationToken))
        {
            var finalUrl = authResponse.RequestMessage?.RequestUri?.ToString()
                           ?? string.Empty;
            var mobileCode = ExtractMobileCode(finalUrl);
            if (mobileCode is null)
            {
                throw new MobileCampusAuthException();
            }

            // 2. WMA login → appToken.
            using var wmaContent = new FormUrlEncodedContent(
                [new KeyValuePair<string, string?>("mobileCode", mobileCode)]);
            using var wmaRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"{MobileCampusBase}/casCampus_wma/chd/{SchoolId}/login")
            {
                Content = wmaContent,
            };
            var wmaResponse = await PostJsonAsync(client, wmaRequest, cancellationToken);
            var wmaToken = JoinTokenParts(wmaResponse, "appToken")
                ?? throw new MobileCampusAuthException();

            // 3. SDK verify.
            var verifyBody = MobileCampusRequestSigner.BuildSignedBodyJson(
                new Dictionary<string, object?>
                {
                    ["campusType"] = 1,
                    ["appKey"] = SdkAppKey,
                    ["appDomain"] = MobileCampusBase,
                    ["schoolId"] = SchoolId,
                    ["wxCode"] = null,
                    ["client"] = null,
                    ["openId"] = null,
                });
            using var verifyRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"{MobileCampusBase}/baseCampus/sdkOpen/verifyWithoutToken.do")
            {
                Content = new StringContent(verifyBody, Encoding.UTF8, "application/json"),
            };
            var verifyResponse = await PostJsonAsync(client, verifyRequest, cancellationToken);
            var isValid = verifyResponse.TryGetValue("isValid", out var isValidValue) &&
                          isValidValue is JsonElement { ValueKind: JsonValueKind.True };
            if (!isValid)
            {
                throw new MobileCampusAuthException("移动校园 SDK 校验未通过");
            }

            // 4. skipLogin → business token.
            var skipLoginBody = MobileCampusRequestSigner.BuildSignedBodyJson(
                new Dictionary<string, object?>
                {
                    ["campusType"] = 1,
                    ["uuId"] = GenerateUuid(),
                    ["wxCode"] = null,
                    ["client"] = null,
                    ["openId"] = null,
                });
            using var skipRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"{MobileCampusBase}/baseCampus/login/skipLogin.do")
            {
                Content = new StringContent(skipLoginBody, Encoding.UTF8, "application/json"),
            };
            skipRequest.Headers.TryAddWithoutValidation("token", wmaToken);
            var skipResponse = await PostJsonAsync(client, skipRequest, cancellationToken);
            var token = JoinTokenParts(skipResponse, "token")
                ?? throw new MobileCampusAuthException();
            return token;
        }
    }

    private static CookieContainer BuildAuthCookieContainer()
    {
        var container = new CookieContainer();
        foreach (var cookie in WebViewSessionStore.Snapshot())
        {
            if (!cookie.Domain.Contains("ids.chd.edu.cn", StringComparison.OrdinalIgnoreCase) &&
                !cookie.Domain.Contains("chd.edu.cn", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            try
            {
                container.Add(new Cookie(
                    cookie.Name,
                    cookie.Value,
                    string.IsNullOrWhiteSpace(cookie.Path) ? "/" : cookie.Path,
                    cookie.Domain.StartsWith('.') ? cookie.Domain : cookie.Domain));
            }
            catch
            {
            }
        }
        return container;
    }

    private static string? ExtractMobileCode(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var query = uri.Query;
            if (!string.IsNullOrWhiteSpace(query))
            {
                var parsed = System.Web.HttpUtility.ParseQueryString(query);
                var code = parsed.Get("mobile_code");
                if (!string.IsNullOrWhiteSpace(code)) return code;
            }
            var fragment = uri.Fragment;
            if (!string.IsNullOrWhiteSpace(fragment))
            {
                var match = System.Text.RegularExpressions.Regex.Match(
                    fragment,
                    @"mobile_code=([^&\s]+)");
                if (match.Success) return match.Groups[1].Value;
            }
        }
        return null;
    }

    private static async Task<Dictionary<string, JsonElement>> PostJsonAsync(
        HttpClient client,
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized
            or System.Net.HttpStatusCode.Forbidden ||
            ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400))
        {
            throw new MobileCampusAuthException();
        }
        if (!response.IsSuccessStatusCode)
        {
            throw new MobileCampusApiException($"移动校园服务返回 HTTP {(int)response.StatusCode}");
        }
        if (LooksLikeAuthenticationPage(body))
        {
            throw new MobileCampusAuthException();
        }
        Dictionary<string, JsonElement>? decoded;
        try
        {
            decoded = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                body, JsonOptions);
        }
        catch (JsonException)
        {
            decoded = null;
        }
        if (decoded is null)
        {
            throw new MobileCampusApiException("移动校园服务返回了无法识别的数据");
        }
        ThrowIfFailed(decoded);
        return decoded;
    }

    private static void ThrowIfFailed(Dictionary<string, JsonElement> map)
    {
        if (map.TryGetValue("msgState", out var msgState) &&
            msgState.ValueKind == JsonValueKind.Number &&
            msgState.GetInt32() != 1)
        {
            var message = GetString(map, "msg");
            if (LooksLikeAuthenticationFailure(message)) throw new MobileCampusAuthException();
            throw new MobileCampusApiException(
                string.IsNullOrWhiteSpace(message) ? "移动校园服务请求失败" : message);
        }
        if (map.TryGetValue("errcode", out var errcode) &&
            errcode.ValueKind == JsonValueKind.Number &&
            errcode.GetInt32() != 0)
        {
            var message = GetString(map, "errmsg");
            if (LooksLikeAuthenticationFailure(message)) throw new MobileCampusAuthException();
            throw new MobileCampusApiException(
                string.IsNullOrWhiteSpace(message) ? "移动校园服务请求失败" : message);
        }
    }

    private static bool LooksLikeAuthenticationPage(string rawBody)
    {
        var lower = rawBody.ToLowerInvariant();
        return lower.Contains("authserver/login") ||
               lower.Contains("统一身份认证") ||
               lower.Contains("cas login") ||
               lower.Contains("protocol/openid-connect") ||
               (lower.Contains("<html") && lower.Contains("登录"));
    }

    private static bool LooksLikeAuthenticationFailure(string message)
    {
        var lower = message.ToLowerInvariant();
        return lower.Contains("login") ||
               lower.Contains("session") ||
               lower.Contains("token") ||
               message.Contains("登录") ||
               message.Contains("未登录") ||
               message.Contains("凭证") ||
               message.Contains("认证") ||
               message.Contains("无权限") ||
               message.Contains("无权");
    }

    private static string? JoinTokenParts(
        Dictionary<string, JsonElement> map,
        string field)
    {
        if (!map.TryGetValue(field, out var value) ||
            value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var parts = value.EnumerateArray()
            .Select(part => part.ToString())
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .ToList();
        return parts.Count == 2 ? string.Join("_", parts) : null;
    }

    private static string GetString(Dictionary<string, JsonElement> map, string field)
    {
        return map.TryGetValue(field, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : value.ValueKind == JsonValueKind.Number ? value.ToString() : string.Empty;
    }

    private static string GenerateUuid()
    {
        return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
    }
}
