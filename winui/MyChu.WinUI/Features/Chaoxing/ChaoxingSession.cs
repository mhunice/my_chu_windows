using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.Chaoxing;

public sealed record ChaoxingSectionResult(
    ChaoxingPageData? Data,
    bool FromCache,
    ChaoxingException? Error);

/// <summary>
/// 学习通宿主会话：独立 Cookie 存储 + HTTP 传输 + 缓存，对照 Flutter
/// <c>chaoxing_session.dart</c>。与校园统一身份会话完全隔离。
/// </summary>
public sealed class ChaoxingSession
{
    public static readonly ChaoxingSession Instance = new();

    private const string MobileUserAgent =
        "Mozilla/5.0 (Linux; Android 12) AppleWebKit/537.36 Chrome/120.0 Mobile Safari/537.36";

    private static readonly HttpClient Client = CreateClient();
    private readonly ChaoxingCookieStore _cookieStore = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ChaoxingStoredSession? _stored;
    private Task? _initialization;

    public ChaoxingSessionState State { get; private set; } = ChaoxingSessionState.Initial;

    /// <summary>身份变化（登录、退出、失效）时触发。</summary>
    public event Action? StateChanged;

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
    }

    public Task InitializeAsync() => _initialization ??= RunInitializeAsync();

    private async Task RunInitializeAsync()
    {
        try
        {
            _stored = await _cookieStore.ReadAsync();
            State = _stored is null
                ? ChaoxingSessionState.Initial
                : new ChaoxingSessionState(ChaoxingSessionStatus.Available, _stored.Uid, _stored.DisplayName);
        }
        catch
        {
            _initialization = null;
            throw;
        }
    }

    /// <summary>验证候选 Cookie 有效后再保存新身份，失败时保留原会话。</summary>
    public async Task VerifyAndSignInAsync(IReadOnlyList<ChaoxingCookie> rawCookies, CancellationToken token = default)
    {
        await InitializeAsync();
        var normalized = ChaoxingCookieNormalizer.Normalize(rawCookies);
        var uid = ChaoxingCookieNormalizer.ExtractUid(normalized)
                  ?? throw new ChaoxingException(ChaoxingFailure.Authentication);
        var verifyUri = new Uri(ChaoxingEndpoints.Courses + "&mcode=" + uid);
        var now = DateTimeOffset.UtcNow;
        var response = await SendAsync("GET", verifyUri, normalized, now, token);
        ChaoxingParser.CheckResponse(response.StatusCode, response.Body, response.Location);
        var courses = ChaoxingParser.ParseCourses(response.Body);
        var updatedCookies = MergeResponseCookies(normalized, verifyUri, response.SetCookieHeaders);
        var displayName = await FetchProfileNameAsync(updatedCookies, token);
        var stored = new ChaoxingStoredSession(uid, displayName, now, updatedCookies);
        await _gate.WaitAsync(token);
        try
        {
            var previousUid = _stored?.Uid;
            await _cookieStore.SaveAsync(stored);
            if (!string.IsNullOrEmpty(previousUid) && previousUid != uid)
            {
                try { ChaoxingCache.Clear(previousUid); } catch { }
            }
            await ChaoxingCache.WriteSectionAsync(uid, ChaoxingSection.Courses,
                new ChaoxingPageData(courses, now, null));
            _stored = stored;
            State = new ChaoxingSessionState(ChaoxingSessionStatus.Available, uid, displayName);
        }
        finally
        {
            _gate.Release();
        }
        StateChanged?.Invoke();
    }

    private async Task<string?> FetchProfileNameAsync(IReadOnlyList<ChaoxingCookie> cookies, CancellationToken token)
    {
        try
        {
            var response = await SendAsync("GET", ChaoxingEndpoints.Profile, cookies,
                DateTimeOffset.UtcNow, token);
            if (response.StatusCode != 200) return null;
            return ChaoxingParser.ProfileName(response.Body);
        }
        catch
        {
            return null;
        }
    }

    public async Task<ChaoxingSectionResult> LoadSectionAsync(
        ChaoxingSection section,
        bool force = false,
        bool cacheOnly = false,
        string? cursor = null,
        CancellationToken token = default)
    {
        await InitializeAsync();
        var stored = _stored;
        if (stored is null) throw new ChaoxingException(ChaoxingFailure.NotSignedIn);
        var uid = stored.Uid;
        var now = DateTimeOffset.UtcNow;

        if (cacheOnly || (!force && cursor is null))
        {
            var cached = await ChaoxingCache.ReadSectionAsync(uid, section, now);
            if (cacheOnly || (cached is not null && ChaoxingCache.IsFresh(cached, now)))
                return new ChaoxingSectionResult(cached, true, null);
        }

        try
        {
            var uri = UriForSection(section, uid);
            var isNotices = section == ChaoxingSection.Notices;
            var response = await SendAsync(isNotices ? "POST" : "GET", uri, stored.Cookies, now, token,
                isNotices ? NoticeRequestBody(cursor, now) : null,
                isNotices ? "application/x-www-form-urlencoded; charset=utf-8" : null);
            ChaoxingParser.CheckResponse(response.StatusCode, response.Body, response.Location);
            var fetchedAt = DateTimeOffset.UtcNow;
            ChaoxingPageData page;
            if (isNotices)
            {
                page = ChaoxingParser.ParseNotices(response.Body, fetchedAt, cursor);
            }
            else
            {
                var items = section == ChaoxingSection.Courses
                    ? ChaoxingParser.ParseCourses(response.Body)
                    : ChaoxingParser.ParseTasks(response.Body, section == ChaoxingSection.Exams, fetchedAt);
                page = new ChaoxingPageData(items, fetchedAt, null);
            }
            if (response.SetCookieHeaders.Count > 0)
            {
                await CommitResponseCookiesAsync(stored.Uid, uri, response.SetCookieHeaders, token);
            }
            if (cursor is null)
            {
                await ChaoxingCache.WriteSectionAsync(uid, section, page);
            }
            if (State.Status == ChaoxingSessionStatus.Unavailable)
            {
                State = State with { Status = ChaoxingSessionStatus.Available };
                StateChanged?.Invoke();
            }
            return new ChaoxingSectionResult(page, false, null);
        }
        catch (ChaoxingException error)
        {
            if (error.Kind == ChaoxingFailure.Authentication && State.IsAuthenticated)
            {
                State = State with { Status = ChaoxingSessionStatus.Unavailable };
                StateChanged?.Invoke();
            }
            if (cursor is null && error.Kind != ChaoxingFailure.Rejected)
            {
                var fallback = await ChaoxingCache.ReadSectionAsync(uid, section, DateTimeOffset.UtcNow);
                if (fallback is not null)
                    return new ChaoxingSectionResult(fallback, true, error);
            }
            return new ChaoxingSectionResult(null, false, error);
        }
    }

    public async Task<ChaoxingNoticeDetail> LoadNoticeDetailAsync(string id, CancellationToken token = default)
    {
        if (!Regex.IsMatch(id, "^[A-Za-z0-9_$-]+$")) throw ChaoxingParser.Invalid;
        await InitializeAsync();
        var stored = _stored;
        if (stored is null) throw new ChaoxingException(ChaoxingFailure.NotSignedIn);
        var uri = ChaoxingEndpoints.NoticeDetail(id);
        var response = await SendAsync("GET", uri, stored.Cookies, DateTimeOffset.UtcNow, token);
        ChaoxingParser.CheckResponse(response.StatusCode, response.Body, response.Location);
        if (response.SetCookieHeaders.Count > 0)
            await CommitResponseCookiesAsync(stored.Uid, uri, response.SetCookieHeaders, token);
        return ChaoxingParser.ParseNoticeDetail(response.Body);
    }

    public async Task SignOutAsync()
    {
        if (_initialization is not null)
        {
            try { await _initialization; } catch { }
        }
        await _gate.WaitAsync();
        try
        {
            var previous = _stored;
            _stored = null;
            State = ChaoxingSessionState.Initial;
            await _cookieStore.ClearAsync();
            if (previous is not null)
            {
                try { ChaoxingCache.Clear(previous.Uid); } catch { }
            }
        }
        finally
        {
            _gate.Release();
        }
        StateChanged?.Invoke();
    }

    public async Task<(long Bytes, int Files)> CacheStatsAsync()
    {
        await InitializeAsync();
        var uid = _stored?.Uid;
        return uid is null ? (0, 0) : ChaoxingCache.Stats(uid);
    }

    /// <summary>当前会话 Cookie，仅用于向 WebView2 播种详情页登录态。</summary>
    public async Task<IReadOnlyList<ChaoxingCookie>> CookiesForWebViewAsync()
    {
        await InitializeAsync();
        var stored = _stored;
        if (stored is null) throw new ChaoxingException(ChaoxingFailure.NotSignedIn);
        return stored.Cookies;
    }

    /// <summary>
    /// 详情 WebView 打开前，按 Flutter 版做法清除超星页面旧 Cookie 并播种当前会话。
    /// </summary>
    public async Task SeedWebViewAsync(Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        var cookies = await CookiesForWebViewAsync();
        foreach (var host in new[]
                 {
                     "https://passport2.chaoxing.com/", "https://i.chaoxing.com/",
                     "https://mooc1.chaoxing.com/", "https://mooc1-api.chaoxing.com/",
                     "https://notice.chaoxing.com/",
                 })
        {
            try
            {
                foreach (var existing in await core.CookieManager.GetCookiesAsync(host))
                {
                    if (existing.Domain.Contains("chaoxing.com", StringComparison.OrdinalIgnoreCase))
                        core.CookieManager.DeleteCookie(existing);
                }
            }
            catch
            {
            }
        }
        var now = DateTimeOffset.UtcNow;
        foreach (var cookie in cookies)
        {
            if (cookie.IsExpired(now)) continue;
            try
            {
                var domain = cookie.HostOnly ? cookie.Domain : "." + cookie.Domain;
                var coreCookie = core.CookieManager.CreateCookie(cookie.Name, cookie.Value, domain, cookie.Path);
                coreCookie.IsSecure = cookie.Secure;
                coreCookie.IsHttpOnly = cookie.HttpOnly;
                if (cookie.Expires is { } expiry)
                    coreCookie.Expires = expiry.ToUnixTimeSeconds();
                core.CookieManager.AddOrUpdateCookie(coreCookie);
            }
            catch
            {
            }
        }
    }

    public async Task ClearCacheAsync()
    {
        await InitializeAsync();
        var uid = _stored?.Uid;
        if (uid is null) return;
        ChaoxingCache.Clear(uid);
    }

    private static Uri UriForSection(ChaoxingSection section, string uid) => section switch
    {
        ChaoxingSection.Courses => new Uri(ChaoxingEndpoints.Courses + "&mcode=" + uid),
        ChaoxingSection.Assignments => ChaoxingEndpoints.Assignments,
        ChaoxingSection.Exams => ChaoxingEndpoints.Exams,
        _ => ChaoxingEndpoints.Notices,
    };

    private static string NoticeRequestBody(string? cursor, DateTimeOffset now)
    {
        var east8Year = now.ToUniversalTime().AddHours(8).Year;
        return ChaoxingEndpoints.BuildQuery(
        [
            ("type", "2"),
            ("notice_type", ""),
            ("lastValue", cursor ?? ""),
            ("sort", ""),
            ("folderUUID", ""),
            ("kw", ""),
            ("startTime", ""),
            ("endTime", ""),
            ("gKw", ""),
            ("gName", ""),
            ("year", east8Year.ToString()),
            ("tag", ""),
            ("fidsCode", ""),
            ("queryFolderNoticePrevYear", "0"),
            ("filterSenderPuids", ""),
            ("filterTags", ""),
        ]);
    }

    private sealed record HttpResponse(int StatusCode, string Body, string? Location,
        IReadOnlyList<string> SetCookieHeaders);

    private async Task<HttpResponse> SendAsync(
        string method, Uri uri, IReadOnlyList<ChaoxingCookie> cookies, DateTimeOffset now,
        CancellationToken token, string? body = null, string? contentType = null)
    {
        if (!ChaoxingEndpoints.AllowsApiUri(uri))
            throw new ArgumentException("Disallowed Chaoxing API URI: " + uri, nameof(uri));
        using var request = new HttpRequestMessage(method == "POST" ? HttpMethod.Post : HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", MobileUserAgent);
        request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        var cookieHeader = ChaoxingCookieNormalizer.HeaderFor(cookies, uri, now);
        if (cookieHeader.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8);
            if (contentType is not null) request.Content.Headers.ContentType =
                System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        }
        HttpResponseMessage response;
        try
        {
            response = await Client.SendAsync(request, token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            throw new ChaoxingException(ChaoxingFailure.Unavailable);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(token);
            var location = response.Headers.Location?.ToString();
            var setCookies = response.Headers.TryGetValues("Set-Cookie", out var values)
                ? values.ToList()
                : [];
            return new HttpResponse((int)response.StatusCode, text, location, setCookies);
        }
    }

    private static List<ChaoxingCookie> MergeResponseCookies(
        IReadOnlyList<ChaoxingCookie> current, Uri requestUri, IReadOnlyList<string> rawHeaders)
    {
        if (rawHeaders.Count == 0) return current.ToList();
        var parsed = new List<ChaoxingCookie>();
        foreach (var raw in rawHeaders)
        {
            try
            {
                var cookie = ParseSetCookie(raw, requestUri);
                if (cookie is not null) parsed.Add(cookie);
            }
            catch
            {
                // 忽略格式异常的 Set-Cookie 头。
            }
        }
        if (parsed.Count == 0) return current.ToList();
        return ChaoxingCookieNormalizer.Normalize(current.Concat(parsed));
    }

    private static ChaoxingCookie? ParseSetCookie(string header, Uri requestUri)
    {
        var parts = header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;
        var nameValue = parts[0].Split('=', 2);
        if (nameValue.Length != 2 || nameValue[0].Length == 0) return null;
        var name = nameValue[0];
        var value = nameValue[1];
        var domain = requestUri.Host.ToLowerInvariant();
        var hostOnly = true;
        var path = "/";
        DateTimeOffset? expires = null;
        var secure = false;
        var httpOnly = false;
        for (var i = 1; i < parts.Length; i++)
        {
            var part = parts[i];
            var index = part.IndexOf('=');
            var key = (index >= 0 ? part[..index] : part).Trim().ToLowerInvariant();
            var val = index >= 0 ? part[(index + 1)..].Trim() : "";
            switch (key)
            {
                case "domain":
                    domain = val.TrimStart('.').ToLowerInvariant();
                    hostOnly = false;
                    break;
                case "path":
                    if (val.Length > 0) path = val;
                    break;
                case "expires":
                    if (DateTimeOffset.TryParse(val, out var parsedExpires)) expires = parsedExpires.ToUniversalTime();
                    break;
                case "max-age":
                    if (long.TryParse(val, out var seconds))
                        expires = DateTimeOffset.UtcNow.AddSeconds(seconds);
                    break;
                case "secure":
                    secure = true;
                    break;
                case "httponly":
                    httpOnly = true;
                    break;
            }
        }
        return new ChaoxingCookie(name, value, domain, hostOnly, path, expires, secure, httpOnly);
    }

    private async Task CommitResponseCookiesAsync(
        string uid, Uri requestUri, IReadOnlyList<string> headers, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            var stored = _stored;
            if (stored is null || stored.Uid != uid) return;
            var merged = MergeResponseCookies(stored.Cookies, requestUri, headers);
            var next = stored with { Cookies = merged };
            await _cookieStore.SaveAsync(next);
            _stored = next;
        }
        finally
        {
            _gate.Release();
        }
    }
}
