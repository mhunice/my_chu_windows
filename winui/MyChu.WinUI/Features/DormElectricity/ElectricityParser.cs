using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.DormElectricity;

/// <summary>
/// Port of the Dart ElectricityParser. Reads data literals only, never JavaScript.
/// Literal patterns use the non-backtracking engine so malformed upstream strings
/// cannot cause unbounded regex backtracking.
/// </summary>
public static partial class ElectricityParser
{
    private const string Quoted = """('(?:\\.|[^'\\])*'|"(?:\\.|[^"\\])*")""";

    [GeneratedRegex(@"\b(?:const|let|var)\s+(\w+)\s*=\s*ref\(\s*" + Quoted + @"\s*\)", RegexOptions.NonBacktracking)]
    private static partial Regex RefPattern();

    [GeneratedRegex(@"\b(\w+)\s*=\s*ref\(\s*JSON\.parse\(\s*" + Quoted + @"\s*\)\s*\)", RegexOptions.NonBacktracking)]
    private static partial Regex ArrayPattern();

    [GeneratedRegex(@"\bbillData\s*=\s*ref\(\s*", RegexOptions.NonBacktracking)]
    private static partial Regex BillDataPattern();

    [GeneratedRegex(@"^[0-9]{8,32}$", RegexOptions.NonBacktracking)]
    private static partial Regex MeterPattern();

    [GeneratedRegex(@"[（(]([^（）()]+)[）)]\s*$", RegexOptions.NonBacktracking)]
    private static partial Regex UsagePattern();

    public static List<ElectricityMeter> Meters(DormElectricityResponse response) => Parse(() =>
    {
        if (response.Body.Contains("errorApp", StringComparison.Ordinal))
            throw UpstreamError(response.Body);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var meters = new List<ElectricityMeter>();
        foreach (var row in Array(response.Body, "data").EnumerateArray())
        {
            RequireObject(row);
            var raw = Field(row, "comAddress");
            var meter = raw.ValueKind switch
            {
                JsonValueKind.String => raw.GetString()!.Trim(),
                // Dart accepts int, not a floating point meter identifier.
                JsonValueKind.Number when IsIntegerLiteral(raw.GetRawText()) => raw.GetRawText(),
                _ => string.Empty,
            };
            if (!MeterPattern().IsMatch(meter)) throw Malformed();
            if (!seen.Add(meter)) continue;
            var pipeline = Text(Field(row, "PipLineName"));
            var usage = pipeline is null ? null : UsagePattern().Match(pipeline);
            meters.Add(new ElectricityMeter(meter,
                usage is { Success: true } ? usage.Groups[1].Value : pipeline));
        }
        return meters;
    });

    private static DormElectricityException UpstreamError(string body)
    {
        var refs = Refs(body);
        var text = refs.GetValueOrDefault("errorMessage");
        return new DormElectricityException("upstream:" +
            (string.IsNullOrEmpty(text) ? "服务器断开" : text));
    }

    public static ElectricityBalance Balance(DormElectricityResponse response, DateTime? now = null) => Parse(() =>
    {
        if (response.Body.Contains("errorApp", StringComparison.Ordinal))
            throw UpstreamError(response.Body);
        var refs = Refs(response.Body);
        var prepaid = Number(refs.GetValueOrDefault("yffye"));
        var total = Number(refs.GetValueOrDefault("zye"));
        var kwh = Number(refs.GetValueOrDefault("zydl"));
        if (prepaid is null && total is null && kwh is null) throw Malformed();
        return new ElectricityBalance(total, prepaid,
            Number(refs.GetValueOrDefault("bzdye")), kwh,
            Text(refs.GetValueOrDefault("dbzt")), Text(refs.GetValueOrDefault("cbsj")),
            Text(refs.GetValueOrDefault("chargeType")), now ?? DateTime.Now);
    });

    public static ElectricityBill Bill(DormElectricityResponse response, string month) => Parse(() =>
    {
        if (response.Month != month) throw Malformed();
        Dictionary<string, JsonElement> data;
        if (response.Body.TrimStart().StartsWith('{'))
        {
            var value = JsonSerializer.Deserialize<JsonElement>(response.Body);
            for (var depth = 0; depth < 5; depth++)
            {
                if (value.ValueKind == JsonValueKind.String)
                    value = JsonSerializer.Deserialize<JsonElement>(value.GetString()!);
                RequireObject(value);
                CheckMonth(Text(Field(value, "month")), month);
                if (HasBillFields(value)) break;
                value = FirstOf(value, "billData", "billdata", "bill", "data");
            }
            RequireObject(value);
            data = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject()) data[property.Name] = property.Value;
        }
        else
        {
            var refs = Refs(response.Body);
            // HTML can silently return the default month: require an exact match.
            if (refs.GetValueOrDefault("month") != month) throw Malformed();
            var match = BillDataPattern().Match(response.Body);
            if (!match.Success) throw Malformed();
            data = BillObject(response.Body, match.Index + match.Length);
        }
        if (!data.ContainsKey("qcdl") && !data.ContainsKey("qmdl") &&
            !data.ContainsKey("ydl") && !data.ContainsKey("ydje")) throw Malformed();
        return new ElectricityBill(month,
            Number(data.GetValueOrDefault("qcdl")), Number(data.GetValueOrDefault("qmdl")),
            Number(data.GetValueOrDefault("ydl")), Number(data.GetValueOrDefault("ydje")));
    });

    public static List<ElectricityDailyUsage> Daily(DormElectricityResponse response, string month) => Parse(() =>
    {
        if (response.Month != month) throw Malformed();
        CheckMonth(Text(Refs(response.Body).GetValueOrDefault("month")), month);
        var result = new List<ElectricityDailyUsage>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Array(response.Body, "comments").EnumerateArray())
        {
            RequireObject(row);
            var raw = Text(Field(row, "sj"))?.Replace("-", string.Empty);
            if (raw is null || raw.Length != 8 || !raw.All(char.IsAsciiDigit) ||
                !DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) ||
                raw[..4] + "-" + raw.Substring(4, 2) != month || !seen.Add(raw))
                throw Malformed();
            result.Add(new ElectricityDailyUsage(date,
                Number(Field(row, "ydl")), Number(Field(row, "ydje"))));
        }
        result.Sort((left, right) => right.Date.CompareTo(left.Date));
        return result;
    });

    private static T Parse<T>(Func<T> action)
    {
        try { return action(); }
        catch (DormElectricityException) { throw; }
        catch (Exception error) when (error is JsonException or FormatException or
            InvalidOperationException or ArgumentException or OverflowException)
        {
            throw Malformed();
        }
    }

    private static DormElectricityException Malformed() => new("malformed");

    private static void RequireObject(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Malformed();
    }

    private static void CheckMonth(string? actual, string requested)
    {
        if (actual is not null && actual != requested) throw Malformed();
    }

    private static bool HasBillFields(JsonElement value) =>
        value.TryGetProperty("qcdl", out _) || value.TryGetProperty("qmdl", out _) ||
        value.TryGetProperty("ydl", out _) || value.TryGetProperty("ydje", out _);

    private static JsonElement Field(JsonElement value, string name) =>
        value.TryGetProperty(name, out var field) ? field : default;

    private static JsonElement FirstOf(JsonElement value, params string[] fields)
    {
        foreach (var field in fields)
        {
            var nested = Field(value, field);
            if (nested.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) return nested;
        }
        return default;
    }

    private static Dictionary<string, string> Refs(string html)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in RefPattern().Matches(html))
            result[match.Groups[1].Value] = LiteralString(match.Groups[2].Value);
        return result;
    }

    private static JsonElement Array(string body, string name)
    {
        foreach (Match match in ArrayPattern().Matches(body))
        {
            if (match.Groups[1].Value != name) continue;
            var result = JsonSerializer.Deserialize<JsonElement>(LiteralString(match.Groups[2].Value));
            if (result.ValueKind != JsonValueKind.Array) throw Malformed();
            return result;
        }
        throw Malformed();
    }

    // A small literal-only reader avoids matching object boundaries inside quoted
    // strings, partial numeric tokens, or executable expressions as field values.
    private static Dictionary<string, JsonElement> BillObject(string body, int index)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        Expect(body, ref index, '{');
        SkipSpace(body, ref index);
        while (index < body.Length && body[index] != '}')
        {
            string key;
            if (body[index] is '\'' or '"') key = LiteralString(ReadQuoted(body, ref index));
            else
            {
                var start = index;
                while (index < body.Length && (char.IsAsciiLetterOrDigit(body[index]) || body[index] == '_')) index++;
                if (start == index) throw Malformed();
                key = body[start..index];
            }
            Expect(body, ref index, ':');
            SkipSpace(body, ref index);
            JsonElement value;
            if (index < body.Length && body[index] is '\'' or '"')
                value = JsonSerializer.SerializeToElement(LiteralString(ReadQuoted(body, ref index)));
            else
            {
                var start = index;
                while (index < body.Length && body[index] is not (',' or '}') && !char.IsWhiteSpace(body[index])) index++;
                value = JsonSerializer.Deserialize<JsonElement>(body[start..index]);
                if (value.ValueKind is not (JsonValueKind.Number or JsonValueKind.Null)) throw Malformed();
            }
            result[key] = value;
            SkipSpace(body, ref index);
            if (index >= body.Length) throw Malformed();
            if (body[index] != ',') break;
            index++;
            SkipSpace(body, ref index);
        }
        Expect(body, ref index, '}');
        Expect(body, ref index, ')');
        return result;
    }

    private static void SkipSpace(string body, ref int index)
    {
        while (index < body.Length && char.IsWhiteSpace(body[index])) index++;
    }

    private static void Expect(string body, ref int index, char expected)
    {
        SkipSpace(body, ref index);
        if (index >= body.Length || body[index++] != expected) throw Malformed();
    }

    private static string ReadQuoted(string body, ref int index)
    {
        var start = index;
        var quote = body[index++];
        while (index < body.Length)
        {
            var ch = body[index++];
            if (ch == quote) return body[start..index];
            if (ch == '\\')
            {
                if (index >= body.Length) throw Malformed();
                index++;
            }
        }
        throw Malformed();
    }

    private static string LiteralString(string literal)
    {
        if (literal.StartsWith('"')) return JsonSerializer.Deserialize<string>(literal)!;
        var result = new StringBuilder();
        for (var index = 1; index < literal.Length - 1; index++)
        {
            var ch = literal[index];
            if (ch != '\\') { result.Append(ch); continue; }
            if (++index >= literal.Length - 1) throw Malformed();
            ch = literal[index];
            if (ch == 'u')
            {
                if (index + 4 >= literal.Length - 1) throw Malformed();
                result.Append((char)int.Parse(literal.Substring(index + 1, 4), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture));
                index += 4;
            }
            else result.Append(ch switch
            {
                'n' => '\n', 'r' => '\r', 't' => '\t', '\'' => '\'', '"' => '"', '\\' => '\\', '/' => '/',
                _ => throw Malformed(),
            });
        }
        return result.ToString();
    }

    private static bool IsIntegerLiteral(string value) =>
        value.All(char.IsAsciiDigit);

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        JsonValueKind.String => Text(value.GetString()),
        JsonValueKind.Number => Text(value.GetRawText()),
        _ => throw Malformed(),
    };

    private static string? Text(string? value)
    {
        var text = value?.Trim();
        if (text is null || text.ToLowerInvariant() is "" or "null" or "undefined" or "none" or "--" or "---") return null;
        if (text.Length > 100) throw Malformed();
        return text;
    }

    private static string? Number(JsonElement value) => Number(Text(value));

    private static string? Number(string? value)
    {
        var text = Text(value);
        if (text is null) return null;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed)) throw Malformed();
        return text;
    }
}
