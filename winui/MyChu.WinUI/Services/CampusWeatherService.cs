using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace MyChu_WinUI.Services;

public sealed record WeatherInfo(string City, double TemperatureC, int WeatherCode, string? LabelOverride = null)
{
    public string TemperatureLabel => $"{Math.Round(TemperatureC)}°C";

    public string Label => LabelOverride ?? WeatherLabel(WeatherCode);

    public static string WeatherLabel(int code)
    {
        if (code is 0 or 1) return "晴";
        if (code == 2) return "多云";
        if (code == 3) return "阴";
        if (code is 45 or 48) return "雾";
        if (code is 51 or 53 or 55) return "毛毛雨";
        if (code is 56 or 57 or 66 or 67) return "冻雨";
        if (code == 61) return "小雨";
        if (code == 63) return "中雨";
        if (code == 65) return "大雨";
        if (code == 71) return "小雪";
        if (code == 73) return "中雪";
        if (code is 75 or 77) return "雪";
        if (code is >= 80 and <= 82) return "阵雨";
        if (code is 85 or 86) return "阵雪";
        if (code is >= 95 and <= 99) return "雷阵雨";
        return "未知";
    }
}

public sealed record CampusWeatherOption(string Id, string DisplayName, double Latitude, double Longitude);

/// <summary>校园天气：Open-Meteo 公开 API，按校区中心点查询，15 分钟内存缓存。</summary>
public static class CampusWeatherService
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, (WeatherInfo Info, DateTimeOffset At)> Cache = new();
    private static List<CampusWeatherOption>? _campuses;

    public static async Task<List<CampusWeatherOption>> LoadCampusesAsync()
    {
        if (_campuses is not null) return _campuses;
        var result = new List<CampusWeatherOption>();
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Map", "campuses.json");
            if (File.Exists(path))
            {
                using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
                if (document.RootElement.TryGetProperty("campuses", out var campuses) &&
                    campuses.ValueKind == JsonValueKind.Array)
                {
                    foreach (var campus in campuses.EnumerateArray())
                    {
                        if (campus.TryGetProperty("enabled", out var enabled) &&
                            enabled.ValueKind == JsonValueKind.False) continue;
                        if (!campus.TryGetProperty("campus_id", out var id) ||
                            !campus.TryGetProperty("display_name", out var name)) continue;
                        if (!campus.TryGetProperty("initial_center", out var center) ||
                            center.ValueKind != JsonValueKind.Array || center.GetArrayLength() < 2) continue;
                        var display = name.GetString() ?? string.Empty;
                        var campusId = id.GetString() ?? string.Empty;
                        if (display.Length == 0 || campusId.Length == 0) continue;
                        var longitude = center[0].GetDouble();
                        var latitude = center[1].GetDouble();
                        result.Add(new CampusWeatherOption(campusId, display, latitude, longitude));
                    }
                }
            }
        }
        catch
        {
        }
        _campuses = result;
        return result;
    }

    public static string CampusShortLabel(string displayName) => displayName switch
    {
        "渭水校区" => "渭水",
        "校本部" => "本部",
        "雁塔校区" => "雁塔",
        "小寨校区" => "小寨",
        _ => displayName,
    };

    public static async Task<WeatherInfo?> FetchAsync(CampusWeatherOption campus, bool force = false)
    {
        await Gate.WaitAsync();
        try
        {
            if (!force && Cache.TryGetValue(campus.Id, out var cached) &&
                DateTimeOffset.UtcNow - cached.At < TimeSpan.FromMinutes(15))
                return cached.Info;
        }
        finally
        {
            Gate.Release();
        }
        WeatherInfo? info = null;
        try
        {
            info = await FetchOpenMeteoAsync(campus);
        }
        catch
        {
        }
        if (info is null)
        {
            try
            {
                info = await FetchWttrAsync(campus);
            }
            catch
            {
            }
        }
        if (info is null) return null;
        await Gate.WaitAsync();
        try
        {
            Cache[campus.Id] = (info, DateTimeOffset.UtcNow);
        }
        finally
        {
            Gate.Release();
        }
        return info;
    }

    private static async Task<WeatherInfo?> FetchOpenMeteoAsync(CampusWeatherOption campus)
    {
        var latitude = campus.Latitude.ToString(CultureInfo.InvariantCulture);
        var longitude = campus.Longitude.ToString(CultureInfo.InvariantCulture);
        var uri = new Uri("https://api.open-meteo.com/v1/forecast" +
                          $"?latitude={latitude}&longitude={longitude}" +
                          "&current=temperature_2m,weather_code&timezone=Asia/Shanghai");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var response = await Client.SendAsync(request);
        if (!response.IsSuccessStatusCode) return null;
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("current", out var current) ||
            current.ValueKind != JsonValueKind.Object) return null;
        if (!current.TryGetProperty("temperature_2m", out var temperature) ||
            temperature.ValueKind != JsonValueKind.Number) return null;
        if (!current.TryGetProperty("weather_code", out var code) ||
            code.ValueKind != JsonValueKind.Number) return null;
        return new WeatherInfo(campus.DisplayName, temperature.GetDouble(), code.GetInt32());
    }

    /// <summary>Open-Meteo 限流时回退到 wttr.in（同为公开免费、按坐标查询）。</summary>
    private static async Task<WeatherInfo?> FetchWttrAsync(CampusWeatherOption campus)
    {
        var latitude = campus.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        var longitude = campus.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        var uri = new Uri($"https://wttr.in/{latitude},{longitude}?format=j1");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
        using var response = await Client.SendAsync(request);
        if (!response.IsSuccessStatusCode) return null;
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("current_condition", out var conditions) ||
            conditions.ValueKind != JsonValueKind.Array || conditions.GetArrayLength() == 0) return null;
        var current = conditions[0];
        if (!current.TryGetProperty("temp_C", out var tempElement)) return null;
        double temperature;
        if (tempElement.ValueKind == JsonValueKind.String)
        {
            if (!double.TryParse(tempElement.GetString(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out temperature)) return null;
        }
        else if (tempElement.ValueKind == JsonValueKind.Number)
        {
            temperature = tempElement.GetDouble();
        }
        else
        {
            return null;
        }
        var description = "";
        if (current.TryGetProperty("lang_zh", out var langZh) && langZh.ValueKind == JsonValueKind.Array &&
            langZh.GetArrayLength() > 0)
            description = ValueOf(langZh[0], "value");
        if (description.Length == 0 && current.TryGetProperty("weatherDesc", out var weatherDesc) &&
            weatherDesc.ValueKind == JsonValueKind.Array && weatherDesc.GetArrayLength() > 0)
            description = ValueOf(weatherDesc[0], "value");
        return new WeatherInfo(campus.DisplayName, temperature, -1, TranslateWttr(description));
    }

    private static string ValueOf(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? (value.GetString() ?? "").Trim()
            : "";

    private static string TranslateWttr(string description)
    {
        var text = description.ToLowerInvariant();
        if (text.Length == 0) return "未知";
        if (text.Contains("thunder")) return "雷阵雨";
        if (text.Contains("snow") || text.Contains("sleet") || text.Contains("blizzard")) return "雪";
        if (text.Contains("freezing")) return "冻雨";
        if (text.Contains("rain") || text.Contains("drizzle") || text.Contains("shower")) return "雨";
        if (text.Contains("smoke")) return "烟霾";
        if (text.Contains("haze")) return "霾";
        if (text.Contains("mist") || text.Contains("fog")) return "雾";
        if (text.Contains("overcast")) return "阴";
        if (text.Contains("partly")) return "多云";
        if (text.Contains("cloud")) return "阴";
        if (text.Contains("sun") || text.Contains("clear")) return "晴";
        return "未知";
    }
}
