using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace MyChu_WinUI.Features.PlateReport;

public sealed record PlateOption(string Key, string Name);
public sealed record PlateConfig(bool Enabled, List<PlateOption> Campuses, List<PlateOption> Reasons);
public sealed record PlateQueryResult(bool Listed, int Count, string? LastAt, Dictionary<string, int> ByCampus);
public sealed record PlateReportResult(int Total);

public sealed class PlateReportException(string code) : Exception(code)
{
    public string Code { get; } = code;
    public static string MessageFor(string code) => code switch
    {
        "bad_plate" => "车牌号格式不正确。",
        "disabled" => "该功能暂未开放。",
        "rate_limited" => "操作过于频繁，请稍后重试。",
        "invalid_option" => "选项无效，请重选。",
        "duplicate" => "该车牌今日已登记过。",
        _ => "服务返回异常，请稍后重试。",
    };
}

/// <summary>Public API at chd-charge.pages.dev. No campus auth, uses a local device ticket for rate limiting.</summary>
public sealed partial class PlateReportService
{
    private const string BaseUrl = "https://chd-charge.pages.dev/api/plate";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };
    private string? _ticket;

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex MonthPattern();

    public async Task<PlateConfig> FetchConfigAsync(CancellationToken token = default)
    {
        var body = await GetJsonAsync(BaseUrl, token);
        if (body.ValueKind != JsonValueKind.Object) throw new PlateReportException("malformed");
        if (body.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False) throw new PlateReportException("malformed");
        var enabled = body.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
        var campuses = ParseOptions(body, "campuses");
        var reasons = ParseOptions(body, "reasons");
        if (!enabled) return new(false, [], []);
        if (campuses.Count == 0 || reasons.Count == 0) throw new PlateReportException("malformed");
        return new(true, campuses, reasons);
    }

    public async Task<PlateQueryResult> QueryAsync(string plate, CancellationToken token = default)
    {
        var normalized = NormalizePlate(plate);
        if (!Regex.IsMatch(normalized, @"^[\u4e00-\u9fa5][A-Z0-9]{5,8}$")) throw new PlateReportException("bad_plate");
        var ticket = await GetTicketAsync(token);
        var body = await GetJsonAsync($"{BaseUrl}?q={Uri.EscapeDataString(normalized)}", token,
            headers: new Dictionary<string, string> { ["x-plate-src"] = ticket });
        if (body.ValueKind != JsonValueKind.Object) throw new PlateReportException("malformed");
        var count = body.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : -1;
        if (count < 0) throw new PlateReportException("malformed");
        var listed = body.TryGetProperty("listed", out var l) && l.ValueKind == JsonValueKind.True || count > 0;
        var lastAt = body.TryGetProperty("lastAt", out var la) && la.ValueKind == JsonValueKind.Number && la.GetInt64() > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(la.GetInt64()).ToOffset(TimeSpan.FromHours(8))
                .ToString("yyyy-MM-dd HH:mm")
            : null;
        var byCampus = new Dictionary<string, int>(StringComparer.Ordinal);
        if (body.TryGetProperty("byCampus", out var bc) && bc.ValueKind == JsonValueKind.Object)
            foreach (var prop in bc.EnumerateObject())
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.GetInt32() > 0)
                    byCampus[prop.Name] = prop.Value.GetInt32();
        return new(listed, count, lastAt, byCampus);
    }

    public async Task<PlateReportResult> ReportAsync(string plate, string reason, string campus,
        CancellationToken token = default)
    {
        var normalized = NormalizePlate(plate);
        if (!Regex.IsMatch(normalized, @"^[\u4e00-\u9fa5][A-Z0-9]{5,8}$")) throw new PlateReportException("bad_plate");
        var ticket = await GetTicketAsync(token);
        var payload = JsonSerializer.Serialize(new { plate = normalized, reason, campus, src = ticket });
        var body = await PostJsonAsync($"{BaseUrl}/report", payload, token);
        var total = body.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : -1;
        if (total < 0) throw new PlateReportException("malformed");
        return new(total);
    }

    private async Task<JsonElement> GetJsonAsync(string url, CancellationToken token,
        Dictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Cache-Control", "no-store");
        if (headers is not null)
            foreach (var (key, value) in headers)
                request.Headers.TryAddWithoutValidation(key, value);
        return await SendAsync(request, token);
    }

    private async Task<JsonElement> PostJsonAsync(string url, string payload, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Cache-Control", "no-store");
        return await SendAsync(request, token);
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var response = await Client.SendAsync(request, token);
        var statusCode = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(token);
        JsonElement decoded;
        try { decoded = JsonSerializer.Deserialize<JsonElement>(body); }
        catch (JsonException) { throw new PlateReportException("malformed"); }
        if (statusCode == 503 && decoded.ValueKind == JsonValueKind.Object &&
            decoded.TryGetProperty("error", out var err) && err.GetString() == "plate_disabled")
            throw new PlateReportException("disabled");
        if (statusCode != 200) throw new PlateReportException("server");
        if (decoded.ValueKind != JsonValueKind.Object) throw new PlateReportException("malformed");
        if (decoded.TryGetProperty("ok", out var ok) && ok.ValueKind != JsonValueKind.True)
        {
            var errorCode = decoded.TryGetProperty("error", out var e) ? e.GetString() ?? "malformed" : "malformed";
            throw new PlateReportException(errorCode);
        }
        return decoded;
    }

    private async Task<string> GetTicketAsync(CancellationToken token)
    {
        if (_ticket is not null) return _ticket;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MyCHU", "plate_ticket.txt");
        try
        {
            if (File.Exists(path))
            {
                var existing = (await File.ReadAllTextAsync(path, token)).Trim();
                if (Regex.IsMatch(existing, @"^[0-9a-f]{32}$")) { _ticket = existing; return existing; }
            }
        }
        catch { }
        var generated = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, generated, token);
        }
        catch { }
        _ticket = generated;
        return generated;
    }

    private static List<PlateOption> ParseOptions(JsonElement root, string field)
    {
        var result = new List<PlateOption>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(field, out var rows) ||
            rows.ValueKind != JsonValueKind.Array) return result;
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            var key = row.TryGetProperty("key", out var k) ? k.GetString() ?? string.Empty : string.Empty;
            var name = row.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            if (key.Length > 0 && name.Length > 0) result.Add(new(key, name));
        }
        return result;
    }

    public static string NormalizePlate(string raw)
    {
        var unified = Regex.Replace(raw, @"[\u2010-\u2015\u2212]", "-");
        var sb = new StringBuilder();
        foreach (var c in unified)
        {
            if (c >= '\uFF01' && c <= '\uFF5E') sb.Append((char)(c - 0xFEE0));
            else sb.Append(c);
        }
        return Regex.Replace(sb.ToString(), @"\s+", "").ToUpperInvariant();
    }
}
