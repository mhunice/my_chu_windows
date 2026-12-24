using System.Text;
using Microsoft.Web.WebView2.Core;

namespace MyChu_WinUI.Services;

public sealed record SessionCookie(string Name, string Value, string Domain, string Path,
    bool Secure, bool HttpOnly, DateTimeOffset? Expires);

/// <summary>Read-only bridge from the shared browser cookie jar to native HTTP clients.</summary>
public static class WebViewSessionStore
{
    private static readonly object Gate = new();
    private static readonly List<SessionCookie> Cookies = [];
    public static event Action? Changed;
    public static readonly string[] CampusAuthOrigins =
    [
        "https://ids.chd.edu.cn", "https://ids.chd.edu.cn/authserver",
        "https://ids.chd.edu.cn/authserver/login", "https://identity.chd.edu.cn",
        "https://identity.chd.edu.cn/auth/realms/chd/protocol/cas/login", "https://portal.chd.edu.cn",
    ];

    public static IReadOnlyList<SessionCookie> Snapshot()
    {
        lock (Gate) { PruneExpired(); return Cookies.ToList(); }
    }
    public static int Count => Snapshot().Count;
    public static bool HasCastgc => Snapshot().Any(c => c.Name.StartsWith("CASTGC", StringComparison.OrdinalIgnoreCase) &&
        c.Value.Length > 0 && (c.Domain.TrimStart('.') == "ids.chd.edu.cn" || c.Domain.TrimStart('.') == "chd.edu.cn"));

    public static async Task<int> CaptureAsync(CoreWebView2 core, IEnumerable<string> origins)
    {
        ArgumentNullException.ThrowIfNull(core);
        var scopes = origins.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            .Select(value => new Uri(value)).ToList();
        var incoming = new Dictionary<string, SessionCookie>(StringComparer.Ordinal);
        foreach (var uri in scopes)
        {
            foreach (var cookie in await core.CookieManager.GetCookiesAsync(uri.AbsoluteUri))
            {
                if (string.IsNullOrEmpty(cookie.Name)) continue;
                DateTimeOffset? expires = null;
                if (!cookie.IsSession && cookie.Expires > 0)
                {
                    try { expires = DateTimeOffset.FromUnixTimeSeconds((long)cookie.Expires); }
                    catch (ArgumentOutOfRangeException) { }
                }
                // Never fabricate a seven-day lifetime. Only the identity server
                // can decide whether a TGT remains valid; save credentials for recovery.
                var item = new SessionCookie(cookie.Name, cookie.Value ?? "", cookie.Domain.ToLowerInvariant(),
                    string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path,
                    cookie.IsSecure, cookie.IsHttpOnly, expires);
                incoming[Key(item)] = item;
            }
        }
        lock (Gate)
        {
            // A deleted/expired browser cookie must also leave the native snapshot,
            // even if GetCookies returned an empty result for that path.
            Cookies.RemoveAll(c => scopes.Any(uri => MatchesDomain(c.Domain, uri.Host) &&
                PathMatches(c.Path, uri.AbsolutePath) && (!c.Secure || uri.Scheme == "https")));
            foreach (var item in incoming.Values)
            {
                Cookies.RemoveAll(c => Key(c) == Key(item));
                Cookies.Add(item);
            }
            PruneExpired();
        }
        Changed?.Invoke();
        return incoming.Count;
    }

    public static string? CookieHeader(Uri uri)
    {
        lock (Gate)
        {
            PruneExpired();
            var items = Cookies.Where(c => MatchesDomain(c.Domain, uri.Host) &&
                PathMatches(c.Path, uri.AbsolutePath) && (!c.Secure || uri.Scheme == "https"))
                .OrderByDescending(c => c.Path.Length).Select(c => c.Name + "=" + c.Value).ToList();
            return items.Count == 0 ? null : string.Join("; ", items);
        }
    }

    public static void Clear()
    {
        lock (Gate) Cookies.Clear();
        Changed?.Invoke();
    }
    private static string Key(SessionCookie c) => string.Join('\0', c.Name, c.Domain, c.Path);
    private static bool MatchesDomain(string domain, string host) =>
        domain.StartsWith('.') ? host.Equals(domain[1..], StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(domain, StringComparison.OrdinalIgnoreCase) : host.Equals(domain, StringComparison.OrdinalIgnoreCase);
    private static bool PathMatches(string cookiePath, string requestPath) => requestPath == cookiePath ||
        requestPath.StartsWith(cookiePath, StringComparison.Ordinal) &&
        (cookiePath.EndsWith('/') || requestPath.Length > cookiePath.Length && requestPath[cookiePath.Length] == '/');
    private static void PruneExpired() => Cookies.RemoveAll(c => c.Expires is { } expires && expires <= DateTimeOffset.UtcNow);
}
