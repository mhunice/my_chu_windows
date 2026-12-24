using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.TronclassRollcall;

/// <summary>WinUI session orchestration; protocol parsing and single-shot HTTP are independently testable.</summary>
public sealed class TronclassRollcallService
{
    private const string CourseBase = "https://course-online.chd.edu.cn";
    private readonly RollcallHttpClient _http = new();

    public async Task<List<RollcallItem>> FetchActiveAsync(WebView2 webView, CancellationToken token)
    {
        var cookie = await EnsureCourseSessionAsync(webView, token);
        JsonElement? response;
        try { response = await _http.RequestAsync(cookie, "GET", "/api/radar/rollcalls", null, token); }
        catch (RollcallException error) when (error.Failure == RollcallFailure.Authentication)
        {
            // Read recovery is allowed once. This branch is never used for PUT.
            cookie = await EnsureCourseSessionAsync(webView, token, force: true);
            response = await _http.RequestAsync(cookie, "GET", "/api/radar/rollcalls", null, token);
        }
        return RollcallProtocol.ParseActive(response?.GetRawText() ?? "null");
    }

    public async Task AnswerNumberAsync(RollcallItem item, string code, WebView2 webView, CancellationToken token)
    {
        if (item.Type != RollcallType.Number || !Regex.IsMatch(code, "^[0-9]{4}$"))
            throw new RollcallException(RollcallFailure.Rejected);
        await AnswerAsync(item, "answer_number_rollcall", new { deviceId = Guid.NewGuid().ToString(), numberCode = code }, webView, token);
    }

    public async Task AnswerQrAsync(RollcallItem item, RollcallQr qr, WebView2 webView, CancellationToken token)
    {
        if (item.Type != RollcallType.Qr) throw new RollcallException(RollcallFailure.Rejected);
        await AnswerAsync(item, "answer_qr_rollcall", new { data = qr.Data, deviceId = Guid.NewGuid().ToString() }, webView, token);
    }

    private async Task AnswerAsync(RollcallItem item, string action, object body, WebView2 webView, CancellationToken token)
    {
        var id = RollcallProtocol.Identifier(item.Id) ?? throw new RollcallException(RollcallFailure.Rejected);
        var cookie = await EnsureCourseSessionAsync(webView, token);
        var response = await _http.RequestAsync(cookie, "PUT", $"/api/rollcall/{id}/{action}", body, token);
        RollcallProtocol.ValidateAnswer(response);
    }

    public static RollcallQrDecodeResult DecodeQr(string raw, RollcallItem item) => RollcallProtocol.DecodeQr(raw, item);

    private static async Task<string> EnsureCourseSessionAsync(WebView2 webView, CancellationToken token, bool force = false)
    {
        var core = await CampusWebViewBootstrap.EnsureAsync(webView);
        var api = new Uri(CourseBase + "/api/radar/rollcalls");
        await WebViewSessionStore.CaptureAsync(core, [api.AbsoluteUri]);
        var cached = WebViewSessionStore.CookieHeader(api);
        if (!force && !string.IsNullOrEmpty(cached)) return cached;
        await CampusWebViewBootstrap.RecoverIdentitySessionAsync(core, token);

        // The requested Source changes before navigation finishes. Wait for a
        // successful final service document, not a fixed 800ms or host string alone.
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (!args.IsSuccess) return;
            if (Uri.TryCreate(sender.Source, UriKind.Absolute, out var uri) && uri.Host == "course-online.chd.edu.cn" &&
                !uri.AbsolutePath.Equals("/login", StringComparison.OrdinalIgnoreCase)) ready.TrySetResult(true);
        }
        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(CourseBase + "/login?next=%2Fuser%2Findex");
            try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(40), token); }
            catch (TimeoutException) { throw new RollcallException(RollcallFailure.Authentication); }
            await WebViewSessionStore.CaptureAsync(core, [api.AbsoluteUri]);
            return WebViewSessionStore.CookieHeader(api) ?? throw new RollcallException(RollcallFailure.Authentication);
        }
        finally { core.NavigationCompleted -= Completed; }
    }
}
