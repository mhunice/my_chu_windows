using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyChu_WinUI.Services;

public sealed record SavedLoginCredential(string Username, string Password);

/// <summary>Local, current-Windows-user DPAPI storage. No plaintext credentials in preferences or logs.</summary>
public static class SilentLoginService
{
    private static readonly object Gate = new();
    private static readonly string CredentialPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyCHU", "credentials.bin");
    private static SavedLoginCredential? _pending;
    private static bool _initialized;
    public static bool HasSavedCredential => File.Exists(CredentialPath);
    public static string? StorageError { get; private set; }

    // Captures only a real submit/click in the trusted top-level identity page.
    public const string CaptureScript = """
(function () {
  if (window !== window.top || location.protocol !== 'https:' ||
      !['ids.chd.edu.cn','identity.chd.edu.cn'].includes(location.hostname)) return;
  if (window.__mychuNativeLoginCaptureInstalled) return;
  window.__mychuNativeLoginCaptureInstalled = true;
  function capture() {
    var u = document.querySelector('#pwdFromId #username, .pwd_login #username, #username');
    var p = document.querySelector('#pwdFromId #password, .pwd_login #password, #password');
    if (!u || !p || !u.value || !p.value) return;
    window.chrome.webview.postMessage({ type:'mychu-login-capture', username:u.value, password:p.value });
  }
  document.addEventListener('submit', capture, true);
  document.addEventListener('click', function (e) {
    if (e.target.closest && e.target.closest('#login_submit, #loginButton, #kc-login')) capture();
  }, true);
})();
""";

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        CampusAuthState.Changed += () => { if (CampusAuthState.IsSignedIn) PersistPending(); };
    }

    public static void SetPending(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) return;
        lock (Gate) _pending = new SavedLoginCredential(username.Trim(), password);
        // Do not overwrite a known-good password based on a stale SignedIn marker.
        // Commit happens only after a confirmed CAS -> campus-service return.
    }

    public static SavedLoginCredential? Load()
    {
        try
        {
            if (!File.Exists(CredentialPath)) return null;
            var encrypted = File.ReadAllBytes(CredentialPath);
            var plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            try
            {
                var value = JsonSerializer.Deserialize<SavedLoginCredential>(plain);
                return value is not null && !string.IsNullOrWhiteSpace(value.Username) && value.Password.Length > 0 ? value : null;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch { return null; }
    }

    public static void Clear()
    {
        lock (Gate) _pending = null;
        if (File.Exists(CredentialPath)) File.Delete(CredentialPath);
    }

    public static string BuildAutoFillScript(string username, string password)
    {
        var credential = JsonSerializer.Serialize(new { username, password });
        return """
(function () {
  if (window !== window.top || location.protocol !== 'https:' ||
      !['ids.chd.edu.cn','identity.chd.edu.cn'].includes(location.hostname)) return 'untrusted';
  if (window.__mychuAutoRecovery) return 'already-installed';
  window.__mychuAutoRecovery = true;
  var credential = __CREDENTIAL__;
  var retries = 0;
  function visible(e) { return e && e.getClientRects().length > 0; }
  function attempt() {
    var u = document.querySelector('#pwdFromId #username, .pwd_login #username, #username');
    var p = document.querySelector('#pwdFromId #password, .pwd_login #password, #password');
    var b = document.querySelector('#login_submit, #loginButton, #kc-login');
    if (!u || !p || !b || b.disabled) {
      if (++retries < 40) setTimeout(attempt, 250);
      else window.chrome.webview.postMessage({type:'mychu-auth-status',state:'form-unavailable'});
      return;
    }
    // Never fight a person already typing, and never bypass a CAPTCHA.
    var captcha = Array.from(document.querySelectorAll('input[name*=captcha i], input[id*=captcha i]'))
      .find(function (e) { return e.type !== 'hidden' && visible(e); });
    if (captcha || (visible(p) && p.value)) {
      window.chrome.webview.postMessage({type:'mychu-auth-status',state:'interaction-required'});
      credential = null; return;
    }
    function setValue(e,v) {
      var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;
      setter.call(e,v);
      e.dispatchEvent(new Event('input',{bubbles:true}));
      e.dispatchEvent(new Event('change',{bubbles:true}));
    }
    setValue(u, credential.username); setValue(p, credential.password);
    credential = null;
    var remember = document.querySelector('#rememberMe, input[name="rememberMe"]');
    if (remember && !remember.checked) remember.click();
    b.click();
    window.chrome.webview.postMessage({type:'mychu-auth-status',state:'submitted'});
  }
  setTimeout(attempt, 250);
  return 'scheduled';
})();
""".Replace("__CREDENTIAL__", credential);
    }

    private static void PersistPending()
    {
        SavedLoginCredential? pending;
        lock (Gate) pending = _pending;
        if (pending is null) return;
        byte[]? plain = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CredentialPath)!);
            plain = JsonSerializer.SerializeToUtf8Bytes(pending);
            var encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            var temporary = CredentialPath + ".tmp";
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, CredentialPath, overwrite: true);
            StorageError = null;
            lock (Gate) if (ReferenceEquals(_pending, pending)) _pending = null;
        }
        catch { StorageError = "本机加密保存失败，下次可能需要重新输入密码。"; }
        finally { if (plain is not null) CryptographicOperations.ZeroMemory(plain); }
    }
}
