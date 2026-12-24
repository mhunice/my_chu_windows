using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyChu_WinUI.Features.Zhihuishu;

/// <summary>
/// 智慧树宿主会话：校园统一身份 CAS 换票 → 智慧树 Cookie 会话 → 加密业务请求。
/// 流程对照 Flutter <c>zhihuishu_session.dart</c>。
/// </summary>
public sealed class ZhihuishuSession
{
    public static readonly ZhihuishuSession Instance = new();

    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Chrome/131.0.0.0 Safari/537.36";

    private static readonly HttpClient Client = CreateClient();
    private readonly ZhihuishuCookieStore _store = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ZhihuishuStoredSession? _stored;
    private Task? _initialization;
    private readonly Dictionary<ZhihuishuCryptoModule, string> _keys = new()
    {
        [ZhihuishuCryptoModule.Home] = ZhihuishuCrypto.DefaultKey(ZhihuishuCryptoModule.Home),
        [ZhihuishuCryptoModule.Smart] = ZhihuishuCrypto.DefaultKey(ZhihuishuCryptoModule.Smart),
        [ZhihuishuCryptoModule.Exam] = ZhihuishuCrypto.DefaultKey(ZhihuishuCryptoModule.Exam),
    };

    public bool IsSignedIn => _stored is not null;
    public string RealName => _stored?.RealName ?? string.Empty;
    public string Uuid => _stored?.Uuid ?? string.Empty;

    public event Action? StateChanged;

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
    }

    public Task InitializeAsync() => _initialization ??= RunInitializeAsync();

    private async Task RunInitializeAsync()
    {
        try
        {
            _stored = await _store.ReadAsync();
        }
        catch
        {
            _stored = null;
        }
    }

    // ---------- CAS exchange ----------

    private async Task<ZhihuishuStoredSession> EnsureSessionAsync(bool force = false)
    {
        await InitializeAsync();
        if (!force && _stored is not null) return _stored;
        if (force) _stored = null;
        throw new ZhihuishuException(ZhihuishuFailure.NotSignedIn);
    }

    /// <summary>
    /// 用共享 WebView2（已登录统一身份）走智慧树校内统一身份入口完成登录，
    /// 再从 CookieManager 回收智慧树 Cookie 并验证为宿主会话。
    /// </summary>
    public async Task LoginWithWebViewAsync(Microsoft.UI.Xaml.Controls.WebView2 webView,
        CancellationToken token = default)
    {
        var core = await Services.CampusWebViewBootstrap.EnsureAsync(webView);
        var arrived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs args)
        {
            try
            {
                var source = core.Source;
                if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && args.IsSuccess &&
                    (uri.Host.EndsWith("zhihuishu.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Host.EndsWith("polymas.com", StringComparison.OrdinalIgnoreCase)))
                    arrived.TrySetResult(true);
            }
            catch
            {
            }
        }
        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(ZhihuishuEndpoints.CasAuthorizeUri.ToString());
            try { await arrived.Task.WaitAsync(TimeSpan.FromSeconds(50), token); }
            catch (TimeoutException)
            {
                throw new ZhihuishuException(ZhihuishuFailure.Unavailable, "智慧树登录页加载超时，请稍后重试。");
            }
            // 等待站点 JS 完成 SSO 与登录态写入，反复尝试校验。
            ZhihuishuStoredSession? session = null;
            for (var attempt = 0; attempt < 30 && session is null; attempt++)
            {
                await Task.Delay(attempt == 0 ? 1500 : 1000, token);
                try { session = await TryHarvestAndVerifyAsync(core); }
                catch (ZhihuishuException) { session = null; }
                if (session is null)
                {
                    var source = core.Source;
                    if (Uri.TryCreate(source, UriKind.Absolute, out var current) &&
                        current.Host.Equals("onlineweb.zhihuishu.com", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            await core.ExecuteScriptAsync(
                                "document.readyState === 'complete' ? 'ok' : 'loading'");
                        }
                        catch
                        {
                        }
                    }
                }
            }
            if (session is null)
                throw new ZhihuishuException(ZhihuishuFailure.Authentication,
                    "智慧树登录未完成，请在网页版完成登录后重试。");
            await _gate.WaitAsync(token);
            try
            {
                await _store.SaveAsync("campus", "1", session);
                _stored = session;
            }
            finally
            {
                _gate.Release();
            }
            StateChanged?.Invoke();
        }
        finally
        {
            core.NavigationCompleted -= Completed;
        }
    }

    private async Task<ZhihuishuStoredSession?> TryHarvestAndVerifyAsync(
        Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        var cookies = new List<ZhihuishuCookie>();
        foreach (var host in new[]
                 {
                     "https://onlineweb.zhihuishu.com/",
                     "https://www.zhihuishu.com/",
                     "https://passport.zhihuishu.com/",
                     "https://user.zhihuishu.com/",
                     "https://zhsoc.zhihuishu.com/",
                     "https://login.zhihuishu.com/",
                     "https://onlineservice-api.zhihuishu.com/",
                     "https://appcomm-user.zhihuishu.com/",
                     "https://cloudapi.polymas.com/",
                 })
        {
            if (!Uri.TryCreate(host, UriKind.Absolute, out var uri)) continue;
            try
            {
                foreach (var cookie in await core.CookieManager.GetCookiesAsync(uri.AbsoluteUri))
                {
                    if (string.IsNullOrEmpty(cookie.Name) || string.IsNullOrEmpty(cookie.Value)) continue;
                    var domain = (cookie.Domain ?? string.Empty).Trim().ToLowerInvariant();
                    var hostOnly = !domain.StartsWith('.');
                    DateTimeOffset? expires = null;
                    if (!cookie.IsSession && cookie.Expires > 0)
                    {
                        try { expires = DateTimeOffset.FromUnixTimeSeconds((long)cookie.Expires); }
                        catch (ArgumentOutOfRangeException) { }
                    }
                    cookies.Add(new ZhihuishuCookie(cookie.Name, cookie.Value, domain.TrimStart('.'),
                        hostOnly, string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path, expires,
                        cookie.IsSecure, cookie.IsHttpOnly));
                }
            }
            catch
            {
            }
        }
        var normalized = ZhihuishuCookieNormalizer.Normalize(cookies);
        if (normalized.Count == 0) return null;
        var now = DateTimeOffset.UtcNow;
        var infoUri = ZhihuishuEndpoints.LoginUserInfoUri(now.ToUnixTimeMilliseconds());
        var headers = new Dictionary<string, string>
        {
            ["User-Agent"] = BrowserUserAgent,
            ["Accept"] = "application/json, text/plain, */*",
            ["Origin"] = "https://onlineweb.zhihuishu.com",
            ["Referer"] = ZhihuishuEndpoints.OnlineWebReferer,
        };
        var cookieHeader = ZhihuishuCookieNormalizer.HeaderFor(normalized, infoUri, now);
        if (cookieHeader.Length > 0) headers["Cookie"] = cookieHeader;
        ZhihuishuHttpResponse response;
        try
        {
            response = await SendAsync("GET", infoUri, headers, null, null, cookieHeader);
        }
        catch (ZhihuishuException)
        {
            return null;
        }
        try
        {
            normalized = ZhihuishuCookieNormalizer.MergeSetCookies(normalized, infoUri,
                response.SetCookieHeaders, now);
            var userInfo = ZhihuishuParser.ParseLoginUserInfo(response.Body);
            var casLogRaw = ZhihuishuCookieNormalizer.CookieValue(normalized, "CASLOGC", now: now);
            var casLog = casLogRaw is null ? null : ZhihuishuParser.ParseCasLogCookie(casLogRaw);
            var uuid = userInfo.Uuid.Length > 0 ? userInfo.Uuid : casLog?.Uuid ?? string.Empty;
            if (uuid.Length == 0) return null;
            var realName = userInfo.RealName.Length > 0 ? userInfo.RealName : casLog?.RealName ?? string.Empty;
            return new ZhihuishuStoredSession(uuid, realName, ZhihuishuEndpoints.DefaultSchoolId, now,
                normalized);
        }
        catch (ZhihuishuException)
        {
            return null;
        }
    }

    // ---------- Authorized requests ----------

    private sealed class AuthorizedOptions
    {
        public ZhihuishuCryptoModule? Module;
        public Func<string, string>? BodyBuilder;
        public Func<string, Uri>? UriBuilder;
        public string? ContentType;
        public Dictionary<string, string> Headers = new();
        public bool RequiresExamHostCas;
        public bool IncludeJtCas;
    }

    private async Task<string> SendAuthorizedAsync(string method, Uri uri, AuthorizedOptions options)
    {
        var authRetried = false;
        var keyRetried = false;
        var examCasRetried = false;
        while (true)
        {
            var session = _stored ?? await EnsureSessionAsync();
            var now = DateTimeOffset.UtcNow;
            if (options.RequiresExamHostCas)
                await EnsureExamHostSessionAsync(uri, force: examCasRetried);
            session = _stored ?? session;
            var activeKey = options.Module is { } module
                ? _keys.TryGetValue(module, out var k) ? k : ZhihuishuCrypto.DefaultKey(module)
                : string.Empty;
            var effectiveUri = options.UriBuilder is not null ? options.UriBuilder(activeKey) : uri;
            var body = options.BodyBuilder is not null ? options.BodyBuilder(activeKey) : null;
            var headers = new Dictionary<string, string>(options.Headers)
            {
                ["User-Agent"] = BrowserUserAgent,
                ["Accept"] = "application/json, text/plain, */*",
            };
            if (options.Module == ZhihuishuCryptoModule.Smart && activeKey.Length > 0)
                headers["XQJZXHIZ"] = ZhihuishuCrypto.EncryptEmptySmartHeader(activeKey);
            if (options.IncludeJtCas)
            {
                var jt = ZhihuishuCookieNormalizer.CookieValue(session.Cookies, "jt-cas", now: now);
                if (!string.IsNullOrEmpty(jt)) headers["Authorization"] = jt;
            }
            var cookie = ZhihuishuCookieNormalizer.HeaderFor(session.Cookies, effectiveUri, now);
            if (cookie.Length > 0) headers["Cookie"] = cookie;
            var resp = await SendAsync(method, effectiveUri, headers, body,
                options.ContentType, cookie);
            if (resp.SetCookieHeaders.Count > 0)
            {
                var merged = ZhihuishuCookieNormalizer.MergeSetCookies(session.Cookies, effectiveUri,
                    resp.SetCookieHeaders, now);
                var next = session with { Cookies = merged };
                _stored = next;
                await _store.SaveAsync("campus", "1", next);
            }
            try
            {
                ZhihuishuParser.CheckApiResponse(resp.StatusCode, resp.Body,
                    resp.Location is not null && Uri.TryCreate(resp.Location, UriKind.Absolute, out var loc) ? loc : null,
                    allowNotFoundAsKeyRefresh: options.Module is not null);
                return resp.Body;
            }
            catch (ZhihuishuNeedsKeyRefreshException)
            {
                if (options.Module is { } module2 && !keyRetried)
                {
                    keyRetried = true;
                    await RefreshKeyAsync(module2);
                    continue;
                }
                throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            }
            catch (ZhihuishuException error) when (error.Kind == ZhihuishuFailure.Authentication)
            {
                if (options.RequiresExamHostCas && !examCasRetried)
                {
                    examCasRetried = true;
                    continue;
                }
                if (!authRetried)
                {
                    authRetried = true;
                    _stored = null;
                    await _store.ClearAsync();
                }
                throw;
            }
        }
    }

    private async Task EnsureExamHostSessionAsync(Uri targetUri, bool force = false)
    {
        var session = _stored ?? await EnsureSessionAsync();
        var now = DateTimeOffset.UtcNow;
        if (!force)
        {
            var existing = ZhihuishuCookieNormalizer.CookieValue(session.Cookies, "SESSION", targetUri, now) ??
                           ZhihuishuCookieNormalizer.CookieValue(session.Cookies, "JSESSIONID", targetUri, now);
            if (!string.IsNullOrEmpty(existing)) return;
        }
        var casUri = ZhihuishuEndpoints.PassportCasLoginUri(targetUri);
        var casCookie = ZhihuishuCookieNormalizer.HeaderFor(session.Cookies, casUri, now);
        var casHeaders = new Dictionary<string, string>
        {
            ["User-Agent"] = BrowserUserAgent,
            ["Referer"] = "https://www.zhihuishu.com/",
        };
        if (casCookie.Length > 0) casHeaders["Cookie"] = casCookie;
        var casResp = await SendAsync("GET", casUri, casHeaders, null, null, casCookie);
        var updated = ZhihuishuCookieNormalizer.MergeSetCookies(session.Cookies, casUri,
            casResp.SetCookieHeaders, now);
        var ticketUri = ResolveLocation(casUri, casResp.Location);
        if (ticketUri is null || string.IsNullOrEmpty(QueryValue(ticketUri, "ticket")))
            throw new ZhihuishuException(ZhihuishuFailure.Authentication);
        var postCookie = ZhihuishuCookieNormalizer.HeaderFor(updated, ticketUri, now);
        var postHeaders = new Dictionary<string, string>
        {
            ["User-Agent"] = BrowserUserAgent,
            ["Referer"] = ZhihuishuEndpoints.ExamWebReferer,
        };
        if (postCookie.Length > 0) postHeaders["Cookie"] = postCookie;
        var verifyResp = await SendAsync("POST", ticketUri, postHeaders, string.Empty,
            "application/x-www-form-urlencoded; charset=utf-8", postCookie);
        updated = ZhihuishuCookieNormalizer.MergeSetCookies(updated, ticketUri,
            verifyResp.SetCookieHeaders, now);
        var next = session with { Cookies = updated };
        _stored = next;
        await _store.SaveAsync("campus", "1", next);
    }

    private async Task RefreshKeyAsync(ZhihuishuCryptoModule module)
    {
        var session = _stored ?? await EnsureSessionAsync();
        var now = DateTimeOffset.UtcNow;
        var uidParam = ZhihuishuCrypto.HandshakeParameter(module);
        var uri = ZhihuishuEndpoints.KeyHandshakeUri(uidParam);
        var headers = new Dictionary<string, string>
        {
            ["User-Agent"] = BrowserUserAgent,
            ["Accept"] = "application/json, text/plain, */*",
            ["Referer"] = ZhihuishuEndpoints.OnlineWebReferer,
        };
        var cookie = ZhihuishuCookieNormalizer.HeaderFor(session.Cookies, uri, now);
        if (cookie.Length > 0) headers["Cookie"] = cookie;
        var resp = await SendAsync("GET", uri, headers, null, null, cookie);
        var sl = ZhihuishuParser.ParseHandshakeKeyResponse(resp.Body);
        _keys[module] = ZhihuishuCrypto.RecoverKey(sl, module);
    }

    // ---------- Sections ----------

    public async Task<ZhihuishuSectionResult> LoadSectionAsync(ZhihuishuSection section, bool force = false)
    {
        try
        {
            var session = await EnsureSessionAsync();
            ZhihuishuSectionPageData page = section switch
            {
                ZhihuishuSection.Courses => await FetchCoursesAsync(session),
                ZhihuishuSection.Assignments => await FetchAssignmentsAsync(session, force),
                _ => await FetchExamsAsync(session, force),
            };
            return new ZhihuishuSectionResult(page, false, null);
        }
        catch (ZhihuishuException error)
        {
            return new ZhihuishuSectionResult(null, false, error);
        }
        catch (Exception error)
        {
            return new ZhihuishuSectionResult(null, false,
                new ZhihuishuException(ZhihuishuFailure.Unavailable, error.Message));
        }
    }

    private async Task<ZhihuishuSectionPageData> FetchCoursesAsync(ZhihuishuStoredSession session)
    {
        var warnings = new List<string>();
        var all = new Dictionary<string, ZhihuishuCourseItem>();
        var success = 0;
        ZhihuishuException? firstError = null;

        async Task Run(string label, Func<Task<List<ZhihuishuCourseItem>>> loader)
        {
            try
            {
                var items = await loader();
                success++;
                foreach (var item in items) all[item.Id] = item;
            }
            catch (ZhihuishuException error) when (error.Kind is not (ZhihuishuFailure.Authentication
                or ZhihuishuFailure.CampusAuthExpired or ZhihuishuFailure.UnboundAccount))
            {
                firstError ??= error;
                warnings.Add(label + "暂不可用");
            }
            catch (ZhihuishuException)
            {
                throw;
            }
            catch
            {
                firstError ??= new ZhihuishuException(ZhihuishuFailure.Unavailable);
                warnings.Add(label + "暂不可用");
            }
        }

        await Task.WhenAll(
            Run("智慧课程", LoadSmartCoursesAsync),
            Run("共享课", LoadShareCoursesAsync),
            Run("翻转课", LoadFlippedCoursesAsync));
        if (success == 0 && firstError is not null) throw firstError;
        return new ZhihuishuSectionPageData(ZhihuishuSection.Courses, DateTimeOffset.UtcNow,
            all.Values.ToList(), [], warnings, false);
    }

    private Task<List<ZhihuishuCourseItem>> LoadSmartCoursesAsync() => SendAuthorizedCoursesAsync(
        ZhihuishuEndpoints.SmartCourseListUri, ZhihuishuCryptoModule.Home,
        new Dictionary<string, string>
        {
            ["Origin"] = "https://onlineweb.zhihuishu.com",
            ["Referer"] = ZhihuishuEndpoints.OnlineWebReferer,
        },
        "application/x-www-form-urlencoded; charset=utf-8",
        key => "secretStr=" + Uri.EscapeDataString(ZhihuishuCrypto.EncryptJson(new { status = 3 }, key)) +
               "&date=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        body => ZhihuishuParser.ParseSmartCourses(body));

    private Task<List<ZhihuishuCourseItem>> LoadShareCoursesAsync() => Task.Run(async () =>
    {
        var merged = new Dictionary<string, ZhihuishuCourseItem>();
        foreach (var status in new[] { 0, 1 })
        {
            var body = await SendAuthorizedAsync("POST", ZhihuishuEndpoints.ShareCourseListUri,
                new AuthorizedOptions
                {
                    Module = ZhihuishuCryptoModule.Home,
                    ContentType = "application/x-www-form-urlencoded; charset=utf-8",
                    Headers =
                    {
                        ["Origin"] = "https://onlineweb.zhihuishu.com",
                        ["Referer"] = ZhihuishuEndpoints.OnlineWebReferer,
                    },
                    BodyBuilder = key => "secretStr=" +
                        Uri.EscapeDataString(ZhihuishuCrypto.EncryptJson(
                            new { status, pageNo = 1, pageSize = 50 }, key)) +
                        "&date=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                });
            foreach (var course in ZhihuishuParser.ParseShareCourses(body, status))
                merged[course.Id] = course;
        }
        return merged.Values.ToList();
    });

    private Task<List<ZhihuishuCourseItem>> LoadFlippedCoursesAsync() =>
        SendAuthorizedCoursesAsync(ZhihuishuEndpoints.FlippedCourseListUri, ZhihuishuCryptoModule.Home,
            new Dictionary<string, string>
            {
                ["Origin"] = "https://onlineweb.zhihuishu.com",
                ["Referer"] = ZhihuishuEndpoints.OnlineWebReferer,
            },
            null,
            key => ZhihuishuCrypto.EncryptJson(new { pageNum = 1, pageSize = 20 }, key),
            body => ZhihuishuParser.ParseFlippedCourses(body), isGet: true);

    private async Task<List<ZhihuishuCourseItem>> SendAuthorizedCoursesAsync(Uri uri,
        ZhihuishuCryptoModule module, Dictionary<string, string> headers, string? contentType,
        Func<string, string> bodyBuilder, Func<string, List<ZhihuishuCourseItem>> parser, bool isGet = false)
    {
        var body = await SendAuthorizedAsync(isGet ? "GET" : "POST", uri, new AuthorizedOptions
        {
            Module = module,
            ContentType = contentType,
            Headers = headers,
            BodyBuilder = isGet ? null : bodyBuilder,
            UriBuilder = isGet
                ? key => new Uri(uri.ToString() + "?secretStr=" + Uri.EscapeDataString(bodyBuilder(key)) +
                                 "&date=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                : null,
        });
        return parser(body);
    }

    private async Task<List<ZhihuishuCourseItem>> LoadCoursesAsync(ZhihuishuStoredSession session)
    {
        var page = await FetchCoursesAsync(session);
        return page.Courses.ToList();
    }

    private async Task<ZhihuishuSectionPageData> FetchAssignmentsAsync(ZhihuishuStoredSession session,
        bool forceCourses)
    {
        var warnings = new List<string>();
        var courses = await LoadCoursesAsync(session);
        var tasks = new Dictionary<string, ZhihuishuTaskItem>();
        var success = 0;
        ZhihuishuException? firstError = null;
        async Task Run(string label, Func<Task<List<ZhihuishuTaskItem>>> loader)
        {
            try
            {
                var items = await loader();
                success++;
                foreach (var item in items) tasks[item.Id] = item;
            }
            catch (ZhihuishuException error) when (error.Kind is not (ZhihuishuFailure.Authentication
                or ZhihuishuFailure.CampusAuthExpired or ZhihuishuFailure.UnboundAccount))
            {
                firstError ??= error;
                warnings.Add(label + "暂不可用");
            }
            catch (ZhihuishuException) { throw; }
            catch { firstError ??= new ZhihuishuException(ZhihuishuFailure.Unavailable); warnings.Add(label + "暂不可用"); }
        }
        await Run("重要提醒作业读取失败", () => LoadImportantRemindersAsync(session, false));
        foreach (var course in courses)
        {
            if (course.Kind == ZhihuishuCourseKind.Smart && course.SupportsTaskLists)
            {
                foreach (var bucket in new[] { 0, 1 })
                    await Run($"智慧课程《{course.Name}》作业读取失败",
                        () => LoadSmartTasksAsync(course, false, bucket));
            }
            else if (course.Kind == ZhihuishuCourseKind.Shared)
            {
                foreach (var submitted in new[] { false, true })
                    await Run($"共享课《{course.Name}》作业读取失败",
                        async () => (await LoadShareHomeworkAsync(course, submitted)).Items.ToList());
            }
            else if (course.Kind == ZhihuishuCourseKind.Flipped)
            {
                await Run($"翻转课《{course.Name}》作业读取失败", () => LoadFlippedTasksAsync(course, false));
            }
        }
        if (success == 0 && firstError is not null) throw firstError;
        var sorted = SortTasks(tasks.Values);
        return new ZhihuishuSectionPageData(ZhihuishuSection.Assignments, DateTimeOffset.UtcNow, [],
            sorted, warnings, false);
    }

    private async Task<ZhihuishuSectionPageData> FetchExamsAsync(ZhihuishuStoredSession session,
        bool forceCourses)
    {
        var warnings = new List<string>();
        var courses = await LoadCoursesAsync(session);
        var tasks = new Dictionary<string, ZhihuishuTaskItem>();
        var success = 0;
        ZhihuishuException? firstError = null;
        async Task Run(string label, Func<Task<List<ZhihuishuTaskItem>>> loader)
        {
            try
            {
                var items = await loader();
                success++;
                foreach (var item in items) tasks[item.Id] = item;
            }
            catch (ZhihuishuException error) when (error.Kind is not (ZhihuishuFailure.Authentication
                or ZhihuishuFailure.CampusAuthExpired or ZhihuishuFailure.UnboundAccount))
            {
                firstError ??= error;
                warnings.Add(label + "暂不可用");
            }
            catch (ZhihuishuException) { throw; }
            catch { firstError ??= new ZhihuishuException(ZhihuishuFailure.Unavailable); warnings.Add(label + "暂不可用"); }
        }
        await Run("未提交考试读取失败", LoadNoCommitExamsAsync);
        await Run("重要提醒考试读取失败", () => LoadImportantRemindersAsync(session, true));
        foreach (var course in courses)
        {
            if (course.Kind == ZhihuishuCourseKind.Smart && course.SupportsTaskLists)
            {
                foreach (var bucket in new[] { 0, 1 })
                    await Run($"智慧课程《{course.Name}》考试读取失败",
                        () => LoadSmartTasksAsync(course, true, bucket));
                await Run($"智慧课程《{course.Name}》待办考试读取失败",
                    () => LoadSmartExamTodoTasksAsync(course));
            }
            else if (course.Kind == ZhihuishuCourseKind.Shared)
            {
                await Run($"共享课《{course.Name}》考试读取失败",
                    () => LoadShareExamsForCourseAsync(session, course));
            }
            else if (course.Kind == ZhihuishuCourseKind.Flipped)
            {
                await Run($"翻转课《{course.Name}》考试读取失败", () => LoadFlippedTasksAsync(course, true));
            }
        }
        if (success == 0 && firstError is not null) throw firstError;
        return new ZhihuishuSectionPageData(ZhihuishuSection.Exams, DateTimeOffset.UtcNow, [],
            SortTasks(tasks.Values), warnings, false);
    }

    private async Task<List<ZhihuishuTaskItem>> LoadSmartTasksAsync(ZhihuishuCourseItem course,
        bool isExam, int bucket)
    {
        var body = await SendAuthorizedAsync("POST", ZhihuishuEndpoints.SmartTaskListApiUri,
            new AuthorizedOptions
            {
                Module = ZhihuishuCryptoModule.Smart,
                ContentType = "application/json",
                Headers =
                {
                    ["Origin"] = ZhihuishuEndpoints.AiWebOrigin,
                    ["Referer"] = ZhihuishuEndpoints.AiWebReferer,
                },
                BodyBuilder = key => new JsonObject
                {
                    ["secretStr"] = ZhihuishuCrypto.EncryptJson(new
                    {
                        courseId = course.CourseId,
                        taskType = isExam ? 2 : 1,
                        taskName = "",
                        status = bucket,
                    }, key),
                    ["date"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                }.ToJsonString(),
            });
        return ZhihuishuParser.ParseSmartTasks(body, course, isExam, bucket);
    }

    private async Task<List<ZhihuishuTaskItem>> LoadSmartExamTodoTasksAsync(ZhihuishuCourseItem course)
    {
        var body = await SendAuthorizedAsync("POST", ZhihuishuEndpoints.SmartExamTodoTasksUri,
            new AuthorizedOptions
            {
                Module = ZhihuishuCryptoModule.Smart,
                ContentType = "application/json",
                Headers =
                {
                    ["Origin"] = ZhihuishuEndpoints.AiWebOrigin,
                    ["Referer"] = ZhihuishuEndpoints.AiWebReferer,
                },
                BodyBuilder = key => new JsonObject
                {
                    ["secretStr"] = ZhihuishuCrypto.EncryptJson(new
                    {
                        classId = course.ClassId,
                        courseId = course.CourseId,
                    }, key),
                    ["date"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                }.ToJsonString(),
            });
        return ZhihuishuParser.ParseSmartExamTodoTasks(body, course);
    }

    private async Task<ZhihuishuShareHomeworkPage> LoadShareHomeworkAsync(ZhihuishuCourseItem course,
        bool submitted)
    {
        var body = await SendAuthorizedAsync("POST", ZhihuishuEndpoints.ShareHomeworkUri,
            new AuthorizedOptions
            {
                Module = ZhihuishuCryptoModule.Exam,
                RequiresExamHostCas = true,
                ContentType = "application/x-www-form-urlencoded; charset=utf-8",
                Headers = { ["Referer"] = ZhihuishuEndpoints.ShareStudyReferer },
                BodyBuilder = key => "secretStr=" + Uri.EscapeDataString(ZhihuishuCrypto.EncryptJson(new
                {
                    recruitId = course.RecruitId,
                    courseId = course.CourseId,
                    flag = submitted ? 2 : 1,
                    pageSize = ZhihuishuParser.ShareHomeworkPageSize,
                    pageNum = 0,
                }, key)),
            });
        return ZhihuishuParser.ParseShareHomework(body, course, submitted);
    }

    private async Task<List<ZhihuishuTaskItem>> LoadShareExamsForCourseAsync(ZhihuishuStoredSession session,
        ZhihuishuCourseItem course)
    {
        var schoolId = session.SchoolId.Length > 0 ? session.SchoolId : ZhihuishuEndpoints.DefaultSchoolId;
        var typeBody = await SendAuthorizedAsync("POST", ZhihuishuEndpoints.ShareExamTypeUri,
            new AuthorizedOptions
            {
                Module = ZhihuishuCryptoModule.Exam,
                RequiresExamHostCas = true,
                ContentType = "application/x-www-form-urlencoded; charset=utf-8",
                Headers = { ["Referer"] = ZhihuishuEndpoints.ExamWebReferer },
                BodyBuilder = key => "secretStr=" + Uri.EscapeDataString(ZhihuishuCrypto.EncryptJson(new
                {
                    recruitId = course.RecruitId,
                    schoolId,
                }, key)),
            });
        var examForm = ZhihuishuParser.ParseShareExamType(typeBody);
        var (endpoint, mode) = examForm switch
        {
            1 => (ZhihuishuEndpoints.ShareFinalExamUri, ZhihuishuExamMode.Online),
            2 => (ZhihuishuEndpoints.ShareRoomExamUri, ZhihuishuExamMode.Room),
            3 => (ZhihuishuEndpoints.ShareOfflineExamUri, ZhihuishuExamMode.Offline),
            _ => (ZhihuishuEndpoints.ShareFinalExamUri, ZhihuishuExamMode.Online),
        };
        var results = new List<ZhihuishuTaskItem>();
        foreach (var submitted in new[] { false, true })
        {
            var body = await SendAuthorizedAsync("POST", endpoint, new AuthorizedOptions
            {
                Module = ZhihuishuCryptoModule.Exam,
                RequiresExamHostCas = true,
                ContentType = "application/x-www-form-urlencoded; charset=utf-8",
                Headers = { ["Referer"] = ZhihuishuEndpoints.ExamWebReferer },
                BodyBuilder = key => "secretStr=" + Uri.EscapeDataString(ZhihuishuCrypto.EncryptJson(new
                {
                    courseId = course.CourseId,
                    recruitId = course.RecruitId,
                    flag = submitted ? 2 : 1,
                }, key)),
            });
            results.AddRange(ZhihuishuParser.ParseShareExams(body, course, mode, submitted));
        }
        return results;
    }

    private async Task<List<ZhihuishuTaskItem>> LoadNoCommitExamsAsync()
    {
        var body = await SendAuthorizedAsync("GET", ZhihuishuEndpoints.NoCommitExamUri,
            new AuthorizedOptions
            {
                Module = ZhihuishuCryptoModule.Home,
                Headers =
                {
                    ["Origin"] = "https://onlineweb.zhihuishu.com",
                    ["Referer"] = ZhihuishuEndpoints.OnlineWebReferer,
                },
                UriBuilder = key => new Uri(ZhihuishuEndpoints.NoCommitExamUri.ToString() +
                    "?secretStr=" + Uri.EscapeDataString(ZhihuishuCrypto.EncryptJson(new { }, key)) +
                    "&date=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            });
        return ZhihuishuParser.ParseNoCommitExams(body);
    }

    private async Task<List<ZhihuishuTaskItem>> LoadImportantRemindersAsync(ZhihuishuStoredSession session,
        bool isExam)
    {
        var uri = new Uri(ZhihuishuEndpoints.ImportantReminderListUri.ToString() +
                          "?uuid=" + Uri.EscapeDataString(session.Uuid) +
                          "&date=" + Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O")));
        var body = await SendAuthorizedAsync("GET", uri, new AuthorizedOptions
        {
            Headers =
            {
                ["Origin"] = "https://onlineweb.zhihuishu.com",
                ["Referer"] = ZhihuishuEndpoints.OnlineWebReferer,
            },
        });
        return ZhihuishuParser.ParseImportantReminders(body, isExam);
    }

    private async Task<List<ZhihuishuTaskItem>> LoadFlippedTasksAsync(ZhihuishuCourseItem course,
        bool isExam)
    {
        var session = _stored ?? await EnsureSessionAsync();
        var baseUri = isExam ? ZhihuishuEndpoints.FlippedExamListUri : ZhihuishuEndpoints.FlippedHomeworkListUri;
        var uri = new Uri(baseUri.ToString() +
                          "?courseId=" + Uri.EscapeDataString(course.CourseId) +
                          "&key=&pageIndex=1&pageSize=20&completeTab=0" +
                          (isExam ? "&uuid=" + Uri.EscapeDataString(session.Uuid) : ""));
        var body = await SendAuthorizedAsync("GET", uri, new AuthorizedOptions
        {
            IncludeJtCas = true,
            Headers = { ["Referer"] = ZhihuishuEndpoints.FlipExamDocumentReferer },
        });
        return ZhihuishuParser.ParseFlippedTasks(body, course, isExam);
    }

    // ---------- Homework detail ----------

    public async Task<ZhihuishuHomeworkDetail> LoadHomeworkDetailAsync(ZhihuishuTaskItem task)
    {
        var session = _stored ?? await EnsureSessionAsync();
        var infoUri = new Uri(ZhihuishuEndpoints.HomeworkDetailInfoUri.ToString() +
                              "?homeworkId=" + Uri.EscapeDataString(task.TaskId) +
                              "&courseId=" + Uri.EscapeDataString(task.CourseId) +
                              "&uuid=" + Uri.EscapeDataString(session.Uuid));
        var infoBody = await SendAuthorizedAsync("GET", infoUri, new AuthorizedOptions
        {
            IncludeJtCas = true,
            Headers = { ["Referer"] = ZhihuishuEndpoints.FlipExamDocumentReferer },
        });
        string? dirBody = null;
        try
        {
            var dirUri = new Uri(ZhihuishuEndpoints.HomeworkDetailDirUri.ToString() +
                                 "?homeworkId=" + Uri.EscapeDataString(task.TaskId) +
                                 "&uuid=" + Uri.EscapeDataString(session.Uuid));
            dirBody = await SendAuthorizedAsync("GET", dirUri, new AuthorizedOptions
            {
                IncludeJtCas = true,
                Headers = { ["Referer"] = ZhihuishuEndpoints.FlipExamDocumentReferer },
            });
        }
        catch (ZhihuishuException error) when (error.Kind is not (ZhihuishuFailure.Authentication
            or ZhihuishuFailure.CampusAuthExpired))
        {
        }
        var preliminary = ZhihuishuParser.ParseHomeworkDetail(infoBody, dirBody, null, task.TaskId,
            task.CourseId, task.CourseName, task.Title);
        string? paperBody = null;
        if (preliminary.IsPaperHomework)
        {
            try
            {
                var paperUri = new Uri(ZhihuishuEndpoints.HomeworkDetailPaperUri.ToString() +
                                       "?homeworkId=" + Uri.EscapeDataString(task.TaskId) +
                                       "&uuid=" + Uri.EscapeDataString(session.Uuid));
                paperBody = await SendAuthorizedAsync("GET", paperUri, new AuthorizedOptions
                {
                    IncludeJtCas = true,
                    Headers = { ["Referer"] = ZhihuishuEndpoints.FlipExamDocumentReferer },
                });
            }
            catch (ZhihuishuException error) when (error.Kind is not (ZhihuishuFailure.Authentication
                or ZhihuishuFailure.CampusAuthExpired))
            {
            }
        }
        return ZhihuishuParser.ParseHomeworkDetail(infoBody, dirBody, paperBody, task.TaskId,
            task.CourseId, task.CourseName, task.Title);
    }

    // ---------- Cache / lifecycle ----------

    public async Task ClearAsync()
    {
        _stored = null;
        await _store.ClearAsync();
        StateChanged?.Invoke();
    }

    /// <summary>详情页/网页版打开前，把当前会话 Cookie 播种到共享 WebView2。</summary>
    public async Task SeedWebViewAsync(Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        var session = _stored ?? await EnsureSessionAsync();
        var now = DateTimeOffset.UtcNow;
        foreach (var host in new[]
                 {
                     "https://onlineweb.zhihuishu.com/",
                     "https://ai-smart-course-student-pro.zhihuishu.com/",
                     "https://onlineexamh5new.zhihuishu.com/",
                     "https://studyh5.zhihuishu.com/",
                     "https://hiexam.zhihuishu.com/",
                     "https://www.zhihuishu.com/",
                     "https://passport.zhihuishu.com/",
                     "https://user.zhihuishu.com/",
                 })
        {
            try
            {
                foreach (var existing in await core.CookieManager.GetCookiesAsync(host))
                {
                    if (existing.Domain.Contains("zhihuishu.com", StringComparison.OrdinalIgnoreCase) ||
                        existing.Domain.Contains("polymas.com", StringComparison.OrdinalIgnoreCase))
                        core.CookieManager.DeleteCookie(existing);
                }
            }
            catch
            {
            }
        }
        foreach (var cookie in session.Cookies)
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

    // ---------- HTTP ----------

    private async Task<ZhihuishuHttpResponse> SendAsync(string method, Uri uri,
        Dictionary<string, string> headers, string? body, string? contentType, string? cookieHeader)
    {
        using var request = new HttpRequestMessage(
            method == "POST" ? HttpMethod.Post : HttpMethod.Get, uri);
        foreach (var (key, value) in headers)
        {
            if (key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
            request.Headers.TryAddWithoutValidation(key, value);
        }
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8,
                contentType is not null ? contentType.Split(';')[0].Trim() : "text/plain");
        }
        try
        {
            using var response = await Client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            var location = response.Headers.Location?.ToString();
            var setCookies = response.Headers.TryGetValues("Set-Cookie", out var values)
                ? values.ToList()
                : new List<string>();
            return new ZhihuishuHttpResponse((int)response.StatusCode, text, location, setCookies);
        }
        catch (HttpRequestException)
        {
            throw new ZhihuishuException(ZhihuishuFailure.Unavailable);
        }
        catch (TaskCanceledException)
        {
            throw new ZhihuishuException(ZhihuishuFailure.Unavailable);
        }
    }

    private static Uri? ResolveLocation(Uri baseUri, string? location)
    {
        if (string.IsNullOrEmpty(location)) return null;
        return Uri.TryCreate(baseUri, location, out var resolved) ? resolved : null;
    }

    private static string? QueryValue(Uri? uri, string key)
    {
        if (uri is null) return null;
        var query = uri.Query.TrimStart('?');
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=');
            var name = index >= 0 ? pair[..index] : pair;
            if (!name.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            var value = index >= 0 ? pair[(index + 1)..] : string.Empty;
            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        return null;
    }

    private static List<ZhihuishuTaskItem> SortTasks(IEnumerable<ZhihuishuTaskItem> items)
    {
        static int Rank(ZhihuishuTaskStatus status) => status switch
        {
            ZhihuishuTaskStatus.Returned => 0,
            ZhihuishuTaskStatus.Pending => 1,
            ZhihuishuTaskStatus.NeedsCheck => 2,
            _ => 3,
        };
        var list = items.ToList();
        list.Sort((a, b) =>
        {
            var rank = Rank(a.Status).CompareTo(Rank(b.Status));
            if (rank != 0) return rank;
            if (a.Status == ZhihuishuTaskStatus.Completed)
            {
                if (a.DueAt is not null && b.DueAt is not null) return b.DueAt.Value.CompareTo(a.DueAt.Value);
            }
            else
            {
                if (a.DueAt is not null && b.DueAt is not null) return a.DueAt.Value.CompareTo(b.DueAt.Value);
            }
            if (a.DueAt is not null && b.DueAt is null) return -1;
            if (a.DueAt is null && b.DueAt is not null) return 1;
            return string.CompareOrdinal(a.Title, b.Title);
        });
        return list;
    }
}
