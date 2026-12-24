using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace MyChu_WinUI.Services;

public static class CampusWebViewBootstrap
{
    private static readonly ConditionalWeakTable<WebView2, Attachment> Attachments = new();
    private static readonly SemaphoreSlim RecoveryGate = new(1, 1);
    private static DateTimeOffset _lastAutomaticSubmit;
    public static string StatusMessage { get; private set; } = "尚未验证登录会话";
    public static event Action? AuthenticationStatusChanged;

    private static void SetStatus(string message)
    {
        StatusMessage = message;
        AuthenticationStatusChanged?.Invoke();
    }

    public static async Task<CoreWebView2> EnsureAsync(WebView2 webView)
    {
        // Resolve the native surface color before creating the browser, so an
        // unpainted document cannot briefly expose the default black surface.
        webView.Style ??= (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["CampusWebViewStyle"];
        await webView.EnsureCoreWebView2Async(await WebViewEnvironment.GetAsync());
        var core = webView.CoreWebView2 ?? throw new InvalidOperationException("WebView2 尚未初始化");
        if (Attachments.TryGetValue(webView, out var existing))
        {
            await existing.Ready;
            return core;
        }
        var state = new Attachment();
        Attachments.Add(webView, state);
        state.Ready = AttachAsync(core, state);
        await state.Ready;
        return core;
    }

    private static async Task AttachAsync(CoreWebView2 core, Attachment state)
    {
        await core.AddScriptToExecuteOnDocumentCreatedAsync(SilentLoginService.CaptureScript);
        core.WebMessageReceived += OnWebMessageReceived;
        core.NavigationStarting += (sender, args) =>
        {
            if (CampusAuthRules.IsTrustedIdentityUrl(args.Uri))
                state.InIdentityFlow = true;
        };
        core.NavigationCompleted += (sender, args) => OnNavigationCompleted(sender, args, state);
        core.NewWindowRequested += (sender, args) =>
        {
            args.Handled = true;
            if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                sender.Navigate(uri.AbsoluteUri);
        };
    }

    private static void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        // Both the sending document and current top-level page must be the real
        // HTTPS identity host; other campus pages must never write credentials.
        if (!CampusAuthRules.IsTrustedIdentityUrl(args.Source) ||
            !CampusAuthRules.IsTrustedIdentityUrl(sender.Source)) return;
        try
        {
            using var envelope = JsonDocument.Parse(args.WebMessageAsJson);
            var root = envelope.RootElement;
            using var inner = root.ValueKind == JsonValueKind.String
                ? JsonDocument.Parse(root.GetString()!) : null;
            if (inner is not null) root = inner.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type)) return;
            if (type.GetString() == "mychu-login-capture")
            {
                if (!root.TryGetProperty("username", out var user) || !root.TryGetProperty("password", out var password) ||
                    user.ValueKind != JsonValueKind.String || password.ValueKind != JsonValueKind.String) return;
                SilentLoginService.SetPending(user.GetString()!, password.GetString()!);
            }
            else if (type.GetString() == "mychu-auth-status")
            {
                var status = root.GetProperty("state").GetString();
                SetStatus(status == "submitted" ? "已用本机加密保存的账号自动登录，正在确认…" :
                    "需要在统一认证页完成验证码或检查账号密码。");
            }
        }
        catch (JsonException) { }
    }

    private static async void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args, Attachment state)
    {
        if (!args.IsSuccess) return;
        var source = sender.Source;
        try
        {
            if (CampusAuthRules.IsTrustedIdentityUrl(source))
            {
                var hasForm = await sender.ExecuteScriptAsync(
                    "!!document.querySelector('#password, input[type=password]')");
                if (hasForm != "true") return;
                CampusAuthState.MarkExpired();
                state.InIdentityFlow = true;
                var credential = SilentLoginService.Load();
                if (credential is null)
                {
                    SetStatus("请登录一次；成功后账号密码将用 Windows 加密保存在本机，以便自动重登。");
                    return;
                }
                // One attempt per minute per view, and a global submission gap
                // avoids simultaneous hidden modules hammering the login form.
                var now = DateTimeOffset.UtcNow;
                if (now - state.LastAttempt < TimeSpan.FromMinutes(1))
                {
                    SetStatus("自动登录尚未成功，请检查验证码或密码；不会连续重复提交。");
                    return;
                }
                if (now - _lastAutomaticSubmit < TimeSpan.FromSeconds(3))
                    await Task.Delay(3000);
                if (sender.Source != source) return;
                state.LastAttempt = DateTimeOffset.UtcNow;
                _lastAutomaticSubmit = state.LastAttempt;
                SetStatus("会话已失效，正在使用本机保存的账号自动重登…");
                await sender.ExecuteScriptAsync(SilentLoginService.BuildAutoFillScript(credential.Username, credential.Password));
                return;
            }
            if (!CampusAuthRules.IsCampusServiceUrl(source)) return;
            await WebViewSessionStore.CaptureAsync(sender,
                WebViewSessionStore.CampusAuthOrigins.Append(source));
            if (sender.Source != source || !state.InIdentityFlow || !WebViewSessionStore.HasCastgc) return;
            // The browser actually returned from CAS to a service and the final
            // document is not another password form. A cookie alone is not proof.
            var passwordForm = await sender.ExecuteScriptAsync("!!document.querySelector('input[type=password]')");
            if (passwordForm == "true") return;
            state.InIdentityFlow = false;
            state.LastAttempt = DateTimeOffset.MinValue;
            CampusAuthState.MarkSignedIn();
            SetStatus(SilentLoginService.StorageError ?? (SilentLoginService.HasSavedCredential
                ? "登录成功；本机已加密保存账号，掉线时会自动重登。"
                : "登录成功；如需自动重登，请用账号密码完成一次登录。"));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
        {
            SetStatus("认证页面已跳转，请稍后重试。");
        }
    }

    /// <summary>Used by native APIs to renew the root CAS cookie through the same hidden browser.</summary>
    public static async Task RecoverIdentitySessionAsync(CoreWebView2 core, CancellationToken token = default)
    {
        if (CampusAuthState.IsSignedIn && DateTimeOffset.UtcNow - CampusAuthState.VerifiedAt < TimeSpan.FromMinutes(2))
        {
            await WebViewSessionStore.CaptureAsync(core, WebViewSessionStore.CampusAuthOrigins);
            return;
        }
        await RecoveryGate.WaitAsync(token);
        try
        {
            if (CampusAuthState.IsSignedIn && DateTimeOffset.UtcNow - CampusAuthState.VerifiedAt < TimeSpan.FromMinutes(2)) return;
            var started = DateTimeOffset.UtcNow;
            core.Navigate("https://ids.chd.edu.cn/authserver/login?service=https%3A%2F%2Fportal.chd.edu.cn%2F");
            while (DateTimeOffset.UtcNow - started < TimeSpan.FromSeconds(40))
            {
                await Task.Delay(250, token);
                if (CampusAuthState.IsSignedIn && CampusAuthState.VerifiedAt >= started)
                {
                    await WebViewSessionStore.CaptureAsync(core, WebViewSessionStore.CampusAuthOrigins);
                    return;
                }
            }
            throw new InvalidOperationException("自动恢复登录未完成；如需验证码，请打开焦点里的统一身份认证页。" );
        }
        finally { RecoveryGate.Release(); }
    }

    private sealed class Attachment
    {
        public Task Ready { get; set; } = Task.CompletedTask;
        public bool InIdentityFlow { get; set; }
        public DateTimeOffset LastAttempt { get; set; }
    }
}
