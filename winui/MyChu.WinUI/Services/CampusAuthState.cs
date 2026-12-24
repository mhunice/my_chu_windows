using System.Text.Json;

namespace MyChu_WinUI.Services;

/// <summary>Verified live session state. A previous-run marker is not evidence that CAS is still alive.</summary>
public static class CampusAuthState
{
    private static readonly string MarkerPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyCHU", "session.json");
    private static bool _initialized;
    public static bool IsSignedIn { get; private set; }
    public static DateTimeOffset VerifiedAt { get; private set; }
    public static event Action? Changed;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        // Browser/profile + a successful CAS service redirect verify the new process.
        IsSignedIn = false;
        VerifiedAt = DateTimeOffset.MinValue;
    }

    public static void MarkSignedIn()
    {
        IsSignedIn = true;
        VerifiedAt = DateTimeOffset.UtcNow;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
            File.WriteAllText(MarkerPath, JsonSerializer.Serialize(new { SignedIn = true, At = VerifiedAt }));
        }
        catch (IOException) { }
        Changed?.Invoke();
    }

    public static void MarkExpired()
    {
        if (!IsSignedIn) return;
        IsSignedIn = false;
        VerifiedAt = DateTimeOffset.MinValue;
        Changed?.Invoke();
    }

    public static void SignOut()
    {
        IsSignedIn = false;
        VerifiedAt = DateTimeOffset.MinValue;
        if (File.Exists(MarkerPath)) File.Delete(MarkerPath);
        SilentLoginService.Clear();
        WebViewSessionStore.Clear();
        Changed?.Invoke();
    }
}
