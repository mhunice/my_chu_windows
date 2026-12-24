using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace MyChu_WinUI.Services;

/// <summary>
/// 校园邮箱（Coremail）登录态保持：WebView2 默认只把持久 Cookie 落盘，
/// 邮箱的会话 Cookie 是 session cookie，关掉应用即丢失。这里把登录后的全部
/// 邮箱 Cookie 用 DPAPI 加密存到本机，下次打开发送前先回填。
/// </summary>
public static class MailSessionService
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "mail-session.bin");

    private static readonly string[] CookieUris =
    [
        "https://mail.chd.edu.cn/",
        "https://163.chd.edu.cn/",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public sealed class SavedCookie
    {
        public string Name { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string Domain { get; set; } = string.Empty;
        public string Path { get; set; } = "/";
        public bool Secure { get; set; }
        public bool HttpOnly { get; set; }
        public int SameSite { get; set; }
        public double Expires { get; set; } = -1;
    }

    public static bool HasSavedSession => File.Exists(FilePath);

    public static async Task SaveAsync(CoreWebView2 core)
    {
        await Gate.WaitAsync();
        try
        {
            var cookies = new Dictionary<string, SavedCookie>(StringComparer.Ordinal);
            foreach (var uri in CookieUris)
            {
                IReadOnlyList<CoreWebView2Cookie> list;
                try
                {
                    list = await core.CookieManager.GetCookiesAsync(uri);
                }
                catch
                {
                    continue;
                }
                foreach (var cookie in list)
                {
                    var key = $"{cookie.Domain}|{cookie.Path}|{cookie.Name}";
                    cookies[key] = new SavedCookie
                    {
                        Name = cookie.Name,
                        Value = cookie.Value,
                        Domain = cookie.Domain,
                        Path = cookie.Path,
                        Secure = cookie.IsSecure,
                        HttpOnly = cookie.IsHttpOnly,
                        SameSite = (int)cookie.SameSite,
                        Expires = cookie.Expires,
                    };
                }
            }
            if (cookies.Count == 0) return;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(cookies.Values.ToList(), JsonOptions);
            var protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + ".tmp";
            await File.WriteAllBytesAsync(temporary, protectedBytes);
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch
        {
            // 保存失败不影响页面本身；下次仍可重新登录。
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task RestoreAsync(CoreWebView2 core)
    {
        await Gate.WaitAsync();
        try
        {
            if (!File.Exists(FilePath)) return;
            var protectedBytes = await File.ReadAllBytesAsync(FilePath);
            var bytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            var cookies = JsonSerializer.Deserialize<List<SavedCookie>>(bytes, JsonOptions) ?? [];
            var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var saved in cookies)
            {
                if (saved.Name.Length == 0 || saved.Domain.Length == 0) continue;
                if (saved.Expires > 0 && saved.Expires <= nowSeconds) continue;
                var cookie = core.CookieManager.CreateCookie(
                    saved.Name, saved.Value, saved.Domain, saved.Path);
                cookie.IsSecure = saved.Secure;
                cookie.IsHttpOnly = saved.HttpOnly;
                cookie.SameSite = (CoreWebView2CookieSameSiteKind)saved.SameSite;
                cookie.Expires = saved.Expires;
                core.CookieManager.AddOrUpdateCookie(cookie);
            }
        }
        catch
        {
            // 文件损坏或 DPAPI 不可用时忽略，用户可重新登录。
        }
        finally
        {
            Gate.Release();
        }
    }

    public static void Clear()
    {
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch
        {
        }
    }
}
