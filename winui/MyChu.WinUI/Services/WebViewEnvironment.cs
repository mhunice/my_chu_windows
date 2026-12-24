using Microsoft.Web.WebView2.Core;

namespace MyChu_WinUI.Services;

/// <summary>
/// One WebView2 profile for the whole application. Keeping the profile under
/// LocalAppData (not beside the executable) preserves cookies and storage when
/// the app is rebuilt/updated, and guarantees every WebView2 control shares
/// the same CAS session.
/// </summary>
public static class WebViewEnvironment
{
    private static Task<CoreWebView2Environment>? _environment;

    public static Task<CoreWebView2Environment> GetAsync() =>
        _environment ??= CreateAsync();

    public static string UserDataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU",
        "WebView2");

    private static async Task<CoreWebView2Environment> CreateAsync()
    {
        Directory.CreateDirectory(UserDataFolder);
        return await CoreWebView2Environment.CreateWithOptionsAsync(
            null,
            UserDataFolder,
            null);
    }
}
