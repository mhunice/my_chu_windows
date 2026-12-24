namespace MyChu_WinUI.Services;

/// <summary>Small, testable origin rules. Never accept credentials from a campus service iframe.</summary>
public static class CampusAuthRules
{
    public static bool IsTrustedIdentityUrl(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
               uri.Scheme == "https" && uri.Port == 443 && uri.UserInfo.Length == 0 &&
               (uri.Host.Equals("ids.chd.edu.cn", StringComparison.OrdinalIgnoreCase) ||
                uri.Host.Equals("identity.chd.edu.cn", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsLoginUrl(string? value)
    {
        if (!IsTrustedIdentityUrl(value)) return false;
        var uri = new Uri(value!);
        return uri.AbsolutePath.StartsWith("/authserver/login", StringComparison.OrdinalIgnoreCase) ||
               uri.AbsolutePath.Contains("/login-actions/", StringComparison.OrdinalIgnoreCase) ||
               uri.AbsolutePath.Contains("/protocol/cas/login", StringComparison.OrdinalIgnoreCase) ||
               uri.AbsolutePath.Contains("/protocol/openid-connect/auth", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsCampusServiceUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || uri.UserInfo.Length != 0) return false;
        return (uri.Host == "chd.edu.cn" || uri.Host.EndsWith(".chd.edu.cn", StringComparison.OrdinalIgnoreCase)) &&
               !IsIdentityHost(uri.Host);
    }

    private static bool IsIdentityHost(string host) =>
        host.Equals("ids.chd.edu.cn", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("identity.chd.edu.cn", StringComparison.OrdinalIgnoreCase);
}
