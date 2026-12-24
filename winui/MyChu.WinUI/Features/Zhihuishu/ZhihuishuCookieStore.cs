using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyChu_WinUI.Features.Zhihuishu;

/// <summary>规范化与匹配智慧树 Cookie，按主机隔离微服务 SESSION（对照 Flutter 版）。</summary>
public static class ZhihuishuCookieNormalizer
{
    private static readonly HashSet<string> SharedRootCookieNames = new(StringComparer.Ordinal)
    {
        "CASTGC", "CASLOGC", "jt-cas",
    };

    public static List<ZhihuishuCookie> MergeSetCookies(
        IEnumerable<ZhihuishuCookie> existing, Uri requestUri,
        IEnumerable<string> setCookieHeaders, DateTimeOffset now)
    {
        var map = new Dictionary<string, ZhihuishuCookie>(StringComparer.Ordinal);
        foreach (var cookie in Normalize(existing)) map[Key(cookie)] = cookie;
        var checkNow = now.ToUniversalTime();
        foreach (var raw in setCookieHeaders)
        {
            var parsed = ParseSetCookie(raw, requestUri);
            if (parsed is null) continue;
            var (name, value, explicitDomain, path, expires, maxAge, secure, httpOnly) = parsed.Value;
            if (name.Length == 0) continue;
            var isSharedRoot = SharedRootCookieNames.Contains(name);
            var domain = isSharedRoot ? "zhihuishu.com"
                : !string.IsNullOrEmpty(explicitDomain) ? explicitDomain!
                : requestUri.Host.ToLowerInvariant();
            if (!IsAllowedDomain(domain)) continue;
            var hostOnly = !isSharedRoot && string.IsNullOrEmpty(explicitDomain);
            var cookiePath = isSharedRoot || string.IsNullOrEmpty(path) ? "/" : path!;
            var maxAgeZero = maxAge is not null && maxAge <= 0;
            DateTimeOffset? finalExpires = expires?.ToUniversalTime();
            if (maxAge is > 0) finalExpires = checkNow.AddSeconds(maxAge.Value);
            var candidate = new ZhihuishuCookie(name, value, domain, hostOnly, cookiePath,
                finalExpires, secure, httpOnly);
            var key = Key(candidate);
            if (value.Length == 0 || maxAgeZero || candidate.IsExpired(checkNow)) map.Remove(key);
            else map[key] = candidate;
        }
        return map.Values.ToList();
    }

    public static bool IsAllowedDomain(string domain)
    {
        var value = domain.ToLowerInvariant();
        return value == "zhihuishu.com" || value.EndsWith(".zhihuishu.com", StringComparison.Ordinal) ||
               value == "polymas.com" || value.EndsWith(".polymas.com", StringComparison.Ordinal);
    }

    public static List<ZhihuishuCookie> Normalize(IEnumerable<ZhihuishuCookie> raw)
    {
        var deduped = new Dictionary<string, ZhihuishuCookie>(StringComparer.Ordinal);
        foreach (var cookie in raw)
        {
            var name = cookie.Name.Trim();
            if (name.Length == 0 || cookie.Value.Length == 0) continue;
            var domain = cookie.Domain.Trim().TrimStart('.').ToLowerInvariant();
            if (!IsAllowedDomain(domain)) continue;
            var isSharedRoot = SharedRootCookieNames.Contains(name);
            var path = cookie.Path.Trim();
            var normalized = cookie with
            {
                Name = name,
                Domain = isSharedRoot ? "zhihuishu.com" : domain,
                HostOnly = isSharedRoot ? false : cookie.HostOnly,
                Path = isSharedRoot ? "/" : (path.Length == 0 ? "/" : path),
                Expires = cookie.Expires?.ToUniversalTime(),
            };
            deduped[Key(normalized)] = normalized;
        }
        return deduped.Values.ToList();
    }

    public static string HeaderFor(IEnumerable<ZhihuishuCookie> cookies, Uri uri, DateTimeOffset now)
    {
        var matching = cookies.Where(cookie => cookie.Matches(uri, now))
            .OrderByDescending(cookie => cookie.Path.Length)
            .ThenByDescending(cookie => cookie.HostOnly ? 1 : 0)
            .ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var parts = new List<string>();
        foreach (var cookie in matching)
        {
            if (!seen.Add(cookie.Name)) continue;
            parts.Add($"{cookie.Name}={cookie.Value}");
        }
        return string.Join("; ", parts);
    }

    public static string? CookieValue(IEnumerable<ZhihuishuCookie> cookies, string name,
        Uri? forUri = null, DateTimeOffset? now = null)
    {
        var checkNow = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        foreach (var cookie in cookies)
        {
            if (cookie.Name != name) continue;
            if (cookie.IsExpired(checkNow)) continue;
            if (forUri is not null && !cookie.Matches(forUri, checkNow)) continue;
            return cookie.Value;
        }
        return null;
    }

    private static string Key(ZhihuishuCookie cookie) =>
        $"{cookie.Name}|{cookie.Domain}|{cookie.HostOnly}|{cookie.Path}";

    private static (string Name, string Value, string? Domain, string? Path, DateTimeOffset? Expires,
        long? MaxAge, bool Secure, bool HttpOnly)? ParseSetCookie(string raw, Uri requestUri)
    {
        var parts = raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;
        var pair = parts[0].Split('=', 2);
        if (pair.Length != 2) return null;
        var name = pair[0].Trim();
        if (name.Length == 0) return null;
        var value = pair[1];
        string? domain = null;
        string? path = null;
        DateTimeOffset? expires = null;
        long? maxAge = null;
        var secure = false;
        var httpOnly = false;
        for (var i = 1; i < parts.Length; i++)
        {
            var part = parts[i];
            var index = part.IndexOf('=');
            var key = (index >= 0 ? part[..index] : part).Trim().ToLowerInvariant();
            var val = index >= 0 ? part[(index + 1)..].Trim() : string.Empty;
            switch (key)
            {
                case "domain":
                    domain = val.TrimStart('.').ToLowerInvariant();
                    break;
                case "path":
                    path = val;
                    break;
                case "expires":
                    if (DateTimeOffset.TryParse(val, out var parsed)) expires = parsed;
                    break;
                case "max-age":
                    if (long.TryParse(val, out var seconds)) maxAge = seconds;
                    break;
                case "secure":
                    secure = true;
                    break;
                case "httponly":
                    httpOnly = true;
                    break;
            }
        }
        return (name, value, domain, path, expires, maxAge, secure, httpOnly);
    }
}

/// <summary>智慧树加密会话存储（DPAPI 当前用户），按校园账号隔离。</summary>
public sealed class ZhihuishuCookieStore
{
    private static readonly string SessionPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "zhihuishu.session.bin");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class WireCookie
    {
        public string Name { get; set; } = "";
        public string Value { get; set; } = "";
        public string Domain { get; set; } = "";
        public bool HostOnly { get; set; }
        public string Path { get; set; } = "/";
        public string? Expires { get; set; }
        public bool Secure { get; set; }
        public bool HttpOnly { get; set; }
    }

    private sealed class WireSession
    {
        public int Schema { get; set; } = 1;
        public string CampusAccountKey { get; set; } = "";
        public string CampusIdentityEpoch { get; set; } = "";
        public string Uuid { get; set; } = "";
        public string RealName { get; set; } = "";
        public string SchoolId { get; set; } = "";
        public string SavedAt { get; set; } = "";
        public List<WireCookie> Cookies { get; set; } = [];
    }

    public static bool HasStoredSession => File.Exists(SessionPath);

    public async Task<ZhihuishuStoredSession?> ReadAsync(string? accountKey = null,
        string? identityEpoch = null)
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            var encrypted = await File.ReadAllBytesAsync(SessionPath);
            var plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            var wire = JsonSerializer.Deserialize<WireSession>(plain, JsonOptions);
            if (wire is null || wire.Uuid.Length == 0 || wire.SavedAt.Length == 0 ||
                wire.Cookies.Count == 0) return null;
            if (accountKey is not null && wire.CampusAccountKey != accountKey) return null;
            if (identityEpoch is not null && wire.CampusIdentityEpoch != identityEpoch) return null;
            if (!DateTimeOffset.TryParse(wire.SavedAt, out var savedAt)) return null;
            var cookies = new List<ZhihuishuCookie>();
            foreach (var item in wire.Cookies)
            {
                DateTimeOffset? expires = null;
                if (!string.IsNullOrEmpty(item.Expires) &&
                    DateTimeOffset.TryParse(item.Expires, out var parsed)) expires = parsed;
                cookies.Add(new ZhihuishuCookie(item.Name, item.Value, item.Domain, item.HostOnly,
                    string.IsNullOrEmpty(item.Path) ? "/" : item.Path, expires, item.Secure, item.HttpOnly));
            }
            return new ZhihuishuStoredSession(wire.Uuid, wire.RealName, wire.SchoolId,
                savedAt.ToUniversalTime(), ZhihuishuCookieNormalizer.Normalize(cookies));
        }
        catch
        {
            return null;
        }
    }

    public async Task SaveAsync(string accountKey, string identityEpoch, ZhihuishuStoredSession session)
    {
        var wire = new WireSession
        {
            CampusAccountKey = accountKey,
            CampusIdentityEpoch = identityEpoch,
            Uuid = session.Uuid,
            RealName = session.RealName,
            SchoolId = session.SchoolId,
            SavedAt = session.SavedAt.ToUniversalTime().ToString("O"),
            Cookies = session.Cookies.Select(cookie => new WireCookie
            {
                Name = cookie.Name,
                Value = cookie.Value,
                Domain = cookie.Domain,
                HostOnly = cookie.HostOnly,
                Path = cookie.Path,
                Expires = cookie.Expires?.ToUniversalTime().ToString("O"),
                Secure = cookie.Secure,
                HttpOnly = cookie.HttpOnly,
            }).ToList(),
        };
        var plain = JsonSerializer.SerializeToUtf8Bytes(wire, JsonOptions);
        var encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(SessionPath)!);
        var temporary = SessionPath + ".tmp";
        await File.WriteAllBytesAsync(temporary, encrypted);
        File.Move(temporary, SessionPath, overwrite: true);
    }

    public Task ClearAsync()
    {
        try
        {
            if (File.Exists(SessionPath)) File.Delete(SessionPath);
        }
        catch
        {
        }
        return Task.CompletedTask;
    }
}
