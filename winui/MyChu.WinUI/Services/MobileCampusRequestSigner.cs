using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyChu_WinUI.Services;

/// <summary>
/// Builds the signed JSON envelope used by `app.chd.edu.cn` mobile campus
/// APIs: `sign = md5("appKey=<appKey>&param=<param>&secure=0&time=<time>")`.
/// Port of the Dart MobileCampusRequestSigner.
/// </summary>
public static class MobileCampusRequestSigner
{
    private const string AppKey = "GiITvn";

    public static string BuildSignedBodyJson(
        Dictionary<string, object?> param,
        DateTimeOffset? now = null)
    {
        var time = (now ?? DateTimeOffset.Now).ToUnixTimeMilliseconds();
        var paramJson = JsonSerializer.Serialize(param, SignerJsonOptions);
        var canonical = $"appKey={AppKey}&param={paramJson}&secure=0&time={time}";
        var sign = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(canonical)));
        var envelope = new Dictionary<string, object?>
        {
            ["appKey"] = AppKey,
            ["param"] = paramJson,
            ["time"] = time,
            ["secure"] = 0,
            ["sign"] = sign,
        };
        return JsonSerializer.Serialize(envelope, SignerJsonOptions);
    }

    private static readonly JsonSerializerOptions SignerJsonOptions = new()
    {
        // Match Dart jsonEncode: no spaces, preserve dictionary order.
        WriteIndented = false,
    };
}
