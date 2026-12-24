using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.TronclassRollcall;

public enum RollcallType { Number, Qr, Radar, Unknown }
public enum RollcallFailure { Network, Authentication, InvalidResponse, Rejected, Ended, Uncertain }

public sealed class RollcallException(RollcallFailure failure) : Exception(MessageFor(failure))
{
    public RollcallFailure Failure { get; } = failure;
    public static string MessageFor(RollcallFailure failure) => failure switch
    {
        RollcallFailure.Network => "签到暂时无法更新，请稍后重试。",
        RollcallFailure.Authentication => "畅课登录已失效，请重新登录后再操作。",
        RollcallFailure.InvalidResponse => "畅课返回异常，请刷新后重试。",
        RollcallFailure.Rejected => "应答未成功，请核对签到码或重新扫码。",
        RollcallFailure.Ended => "本次点名已结束。",
        RollcallFailure.Uncertain => "应答结果待确认，请刷新签到状态后查看。",
        _ => "签到异常，请稍后重试。",
    };
}

public sealed record RollcallItem(string Id, string CourseId, string CourseTitle, RollcallType Type)
{
    public string TypeLabel => Type switch
    {
        RollcallType.Number => "数字点名", RollcallType.Qr => "扫码点名",
        RollcallType.Radar => "雷达点名", _ => "畅课点名",
    };
}
public sealed record RollcallQr(object Data);
public sealed record RollcallQrDecodeResult(RollcallQr? Qr, string? FailureMessage);

/// <summary>Pure protocol rules; never opens a connection or follows a scanned URL.</summary>
public static class RollcallProtocol
{
    private const string CourseBase = "https://course-online.chd.edu.cn";
    private const string WrongCourse = "请扫描当前课程的签到二维码。";
    private const string InvalidQr = "二维码不是有效的签到码，请重新扫描。";
    private const string UnrecognizedQr = "二维码无法识别，请重新扫描。";
    private const string Mismatch = "二维码与当前点名不匹配，请重新扫描。";

    public static string? Identifier(object? value)
    {
        string? text = value switch
        {
            string s => s,
            int n => n.ToString(CultureInfo.InvariantCulture),
            long n => n.ToString(CultureInfo.InvariantCulture),
            JsonElement { ValueKind: JsonValueKind.String } e => e.GetString(),
            JsonElement { ValueKind: JsonValueKind.Number } e => e.GetRawText(),
            _ => null,
        };
        if (text is null || !Regex.IsMatch(text, @"\A[0-9]+\z")) return null;
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number.ToString(CultureInfo.InvariantCulture) : null;
    }

    public static List<RollcallItem> ParseActive(string json)
    {
        var root = DecodeResponse(200, json, false)!.Value;
        if (!root.TryGetProperty("rollcalls", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new RollcallException(RollcallFailure.InvalidResponse);
        var result = new Dictionary<string, RollcallItem>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
                throw new RollcallException(RollcallFailure.InvalidResponse);
            if (Text(Field(row, "rollcall_status")) != "in_progress" ||
                Field(row, "is_expired").ValueKind != JsonValueKind.False ||
                Text(Field(row, "status")) != "absent") continue;
            var id = Identifier(Field(row, "rollcall_id"));
            var course = Identifier(Field(row, "course_id"));
            if (id is null || course is null) throw new RollcallException(RollcallFailure.InvalidResponse);
            var type = Text(Field(row, "source")) switch
            {
                "number" => RollcallType.Number, "qr" => RollcallType.Qr,
                "radar" => RollcallType.Radar, _ => RollcallType.Unknown,
            };
            result.TryAdd(id, new RollcallItem(id, course, Text(Field(row, "course_title"))?.Trim() ?? "", type));
        }
        return result.Values.ToList();
    }

    /// <summary>Returned elements own a cloned backing document, independent of local disposal.</summary>
    public static JsonElement? DecodeResponse(int status, string body, bool answer)
    {
        var text = body.Trim();
        if (status is 401 or 403 || status is >= 300 and < 400 || text.StartsWith('<'))
            throw new RollcallException(RollcallFailure.Authentication);
        if (status == 410) throw new RollcallException(RollcallFailure.Ended);
        JsonElement? root = null;
        if (text.Length > 0)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                root = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                if (status == 200) throw new RollcallException(answer ? RollcallFailure.Uncertain : RollcallFailure.InvalidResponse);
            }
        }
        if (answer && root is { ValueKind: JsonValueKind.Object } map && IsEnded(map))
            throw new RollcallException(RollcallFailure.Ended);
        if (status != 200)
            throw new RollcallException(answer ? status >= 500 ? RollcallFailure.Uncertain : RollcallFailure.Rejected : RollcallFailure.Network);
        if (answer && text.Length == 0) return null;
        if (root is not { ValueKind: JsonValueKind.Object })
            throw new RollcallException(answer ? RollcallFailure.Uncertain : RollcallFailure.InvalidResponse);
        return root;
    }

    public static void ValidateAnswer(JsonElement? root)
    {
        if (root is null) return;
        var map = root.Value;
        if (map.ValueKind != JsonValueKind.Object) throw new RollcallException(RollcallFailure.Uncertain);
        if (IsEnded(map)) throw new RollcallException(RollcallFailure.Ended);
        var status = Field(map, "status");
        var error = Field(map, "error");
        if (Field(map, "success").ValueKind == JsonValueKind.False ||
            Field(map, "ok").ValueKind == JsonValueKind.False || status.ValueKind == JsonValueKind.False ||
            (error.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.False) &&
             !(error.ValueKind == JsonValueKind.String && error.GetString() == "")) ||
            (Text(status) is string s && Regex.IsMatch(s, "error|fail|invalid|wrong|denied", RegexOptions.IgnoreCase)))
            throw new RollcallException(RollcallFailure.Rejected);
    }

    private static bool IsEnded(JsonElement root)
    {
        var state = Field(root, "rollcall_status");
        if (state.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) state = Field(root, "status");
        return Text(state) is "ended" or "expired" or "closed" or "finished" ||
               Text(Field(root, "error")) is "rollcall_ended" or "rollcall_expired" ||
               Field(root, "is_expired").ValueKind == JsonValueKind.True;
    }

    public static RollcallQrDecodeResult DecodeQr(string rawValue, RollcallItem rollcall)
    {
        try
        {
            var raw = rawValue.Trim();
            JsonElement decoded;
            if (raw.StartsWith('{')) decoded = ParseJson(raw);
            else
            {
                // Relative /j is allowed; an authority without an https scheme is not.
                if (raw.Contains('#') || raw.Contains('\\') || raw.StartsWith("//")) return new(null, WrongCourse);
                Uri uri;
                if (raw.StartsWith('/')) uri = new Uri(new Uri(CourseBase), raw);
                else if (!Uri.TryCreate(raw, UriKind.Absolute, out uri!))
                    return new(null, WrongCourse);
                if (uri.Scheme != "https" || uri.Host != "course-online.chd.edu.cn" || uri.Port != 443 ||
                    uri.UserInfo.Length != 0 || (uri.AbsolutePath != "/j" && uri.AbsolutePath != "/scanner-jumper"))
                    return new(null, WrongCourse);
                var query = Query(uri.Query);
                decoded = default;
                if (query.TryGetValue("_p", out var plain))
                {
                    try { decoded = ParseJson(plain); }
                    catch (JsonException) { /* Try dictionary/escape form, not cryptography. */ }
                }
                if (decoded.ValueKind != JsonValueKind.Object || !decoded.EnumerateObject().Any())
                    decoded = DecodePacked(query.GetValueOrDefault("p", ""));
            }
            if (decoded.ValueKind != JsonValueKind.Object || !decoded.TryGetProperty("data", out var data) ||
                data.ValueKind == JsonValueKind.Null || (data.ValueKind == JsonValueKind.String && data.GetString() == ""))
                return new(null, InvalidQr);
            foreach (var (key, expected) in new[] { ("rollcallId", rollcall.Id), ("courseId", rollcall.CourseId) })
                if (decoded.TryGetProperty(key, out var id) && Identifier(id) != expected) return new(null, Mismatch);
            // A boxed cloned JsonElement preserves numbers, bools, arrays, maps and strings on serialization.
            return new(new RollcallQr(data.Clone()), null);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or OverflowException or ArgumentException)
        {
            return new(null, UnrecognizedQr);
        }
    }

    private static JsonElement ParseJson(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
    private static JsonElement Field(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Dictionary<string, string> Query(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            result[Uri.UnescapeDataString(pair[0].Replace('+', ' '))] =
                pair.Length == 2 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "";
        }
        return result;
    }
    private static readonly string[] PackedKeys =
    [ "courseId", "activityId", "activityType", "data", "rollcallId", "groupSetId", "accessCode", "action", "enableGroupRollcall", "createUser", "joinCourse" ];

    private static JsonElement DecodePacked(string text)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var segment in text.Split('!', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = segment.IndexOf('~');
            if (separator < 0) throw new FormatException("Invalid QR segment");
            var key = segment[..separator];
            if (TryBase36(key, out var index) && index >= 0 && index < PackedKeys.Length) key = PackedKeys[(int)index];
            if (result.ContainsKey(key)) throw new FormatException("Duplicate QR key");
            var value = segment[(separator + 1)..];
            if (value.StartsWith('\u001a'))
                result[key] = value switch
                {
                    "\u001a1" => true, "\u001a0" => false, "\u001a2" => "classroom-exam",
                    "\u001a3" => "feedback", "\u001a4" => "vote", _ => value,
                };
            else if (value.StartsWith('\u0010'))
            {
                var parts = value[1..].Split('.');
                if (parts.Length > 2 || parts.Any(p => !TryBase36(p, out _))) throw new FormatException("Invalid QR number");
                var numbers = parts.Select(p => { TryBase36(p, out var n); return n; }).ToArray();
                if (numbers.Length == 1) result[key] = numbers[0];
                else result[key] = double.Parse(numbers[0].ToString(CultureInfo.InvariantCulture) + "." + numbers[1].ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
            else result[key] = value.Replace('\u001f', '~').Replace('\u001e', '!');
        }
        return JsonSerializer.SerializeToElement(result);
    }
    private static bool TryBase36(string text, out long value)
    {
        value = 0;
        if (text.Length == 0) return false;
        var negative = text[0] == '-';
        var start = negative || text[0] == '+' ? 1 : 0;
        if (start == text.Length) return false;
        // Accumulate negatively so Int64.MinValue is representable too.
        try
        {
            for (var i = start; i < text.Length; i++)
            {
                var c = char.ToLowerInvariant(text[i]);
                var digit = c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'z' ? c - 'a' + 10 : -1;
                if (digit < 0) return false;
                value = checked(value * 36 - digit);
            }
            if (!negative) value = checked(-value);
            return true;
        }
        catch (OverflowException) { value = 0; return false; }
    }
}
