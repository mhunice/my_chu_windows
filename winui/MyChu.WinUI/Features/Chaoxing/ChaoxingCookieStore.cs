using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyChu_WinUI.Features.Chaoxing;

/// <summary>规范化学习通 Cookie（对照 Flutter ChaoxingCookieNormalizer）。</summary>
public static class ChaoxingCookieNormalizer
{
    private static readonly HashSet<string> SharedAuthCookieNames = new(StringComparer.Ordinal)
    {
        "_uid", "UID", "vc3", "uf", "_d", "fid", "DSSTASH_LOG", "xxtenc", "lv",
        "sso_puid", "source", "cx_p_token", "p_auth_token",
    };

    public static List<ChaoxingCookie> Normalize(IEnumerable<ChaoxingCookie> raw)
    {
        var deduped = new Dictionary<string, ChaoxingCookie>(StringComparer.Ordinal);
        foreach (var cookie in raw)
        {
            var name = cookie.Name.Trim();
            if (name.Length == 0 || cookie.Value.Length == 0) continue;
            var normalizedDomain = cookie.Domain.Trim().TrimStart('.').ToLowerInvariant();
            if (normalizedDomain != "chaoxing.com" &&
                !normalizedDomain.EndsWith(".chaoxing.com", StringComparison.Ordinal))
                continue;
            var isSharedAuth = SharedAuthCookieNames.Contains(name);
            var path = cookie.Path.Trim();
            var normalized = cookie with
            {
                Name = name,
                Domain = isSharedAuth ? "chaoxing.com" : normalizedDomain,
                HostOnly = isSharedAuth ? false : cookie.HostOnly,
                Path = isSharedAuth ? "/" : (path.Length == 0 ? "/" : path),
                Expires = cookie.Expires?.ToUniversalTime(),
            };
            deduped[$"{normalized.Name}|{normalized.Domain}|{normalized.HostOnly}|{normalized.Path}"] = normalized;
        }
        return deduped.Values.ToList();
    }

    public static string? ExtractUid(IEnumerable<ChaoxingCookie> cookies)
    {
        foreach (var name in new[] { "_uid", "UID" })
        {
            foreach (var cookie in cookies)
            {
                if (cookie.Name == name && System.Text.RegularExpressions.Regex.IsMatch(cookie.Value, "^\\d+$"))
                    return cookie.Value;
            }
        }
        return null;
    }

    public static string HeaderFor(IEnumerable<ChaoxingCookie> cookies, Uri uri, DateTimeOffset now)
    {
        var matching = cookies.Where(cookie => cookie.Matches(uri, now))
            .OrderByDescending(cookie => cookie.Path.Length)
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
}

/// <summary>学习通会话加密存储（DPAPI 当前用户，独立于校园会话文件）。</summary>
public sealed class ChaoxingCookieStore
{
    private static readonly string SessionPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "chaoxing.session.bin");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    private sealed class WireCookie
    {
        public string Name { get; set; } = "";
        public string Value { get; set; } = "";
        public string Domain { get; set; } = "";
        public bool HostOnly { get; set; }
        public string Path { get; set; } = "/";
        public string? Expires { get; set; }
        public bool Secure { get; set; } = true;
        public bool HttpOnly { get; set; }
    }

    private sealed class WireSession
    {
        public int Schema { get; set; } = 2;
        public string Uid { get; set; } = "";
        public string? DisplayName { get; set; }
        public string SavedAt { get; set; } = "";
        public List<WireCookie> Cookies { get; set; } = [];
    }

    public static bool HasStoredSession => File.Exists(SessionPath);

    public async Task<ChaoxingStoredSession?> ReadAsync()
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            var encrypted = await File.ReadAllBytesAsync(SessionPath);
            var plain = System.Security.Cryptography.ProtectedData.Unprotect(
                encrypted, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            var wire = JsonSerializer.Deserialize<WireSession>(plain, JsonOptions);
            if (wire is null || string.IsNullOrEmpty(wire.Uid) ||
                !System.Text.RegularExpressions.Regex.IsMatch(wire.Uid, "^\\d+$") ||
                string.IsNullOrEmpty(wire.SavedAt) || wire.Cookies.Count == 0)
                return null;
            if (!DateTimeOffset.TryParse(wire.SavedAt, out var savedAt)) return null;
            var cookies = new List<ChaoxingCookie>();
            foreach (var item in wire.Cookies)
            {
                DateTimeOffset? expires = null;
                if (!string.IsNullOrEmpty(item.Expires) && DateTimeOffset.TryParse(item.Expires, out var parsed))
                    expires = parsed;
                cookies.Add(new ChaoxingCookie(item.Name, item.Value, item.Domain, item.HostOnly,
                    string.IsNullOrEmpty(item.Path) ? "/" : item.Path, expires, item.Secure, item.HttpOnly));
            }
            if (cookies.Count == 0) return null;
            return new ChaoxingStoredSession(wire.Uid, wire.DisplayName, savedAt.ToUniversalTime(),
                ChaoxingCookieNormalizer.Normalize(cookies));
        }
        catch
        {
            return null;
        }
    }

    public async Task SaveAsync(ChaoxingStoredSession session)
    {
        var wire = new WireSession
        {
            Uid = session.Uid,
            DisplayName = session.DisplayName,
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
        var encrypted = System.Security.Cryptography.ProtectedData.Protect(
            plain, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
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
