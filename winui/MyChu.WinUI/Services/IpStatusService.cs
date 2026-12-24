using System.Net.Http;
using System.Text.Json;

namespace MyChu_WinUI.Services;

public sealed record CampusNetworkStatus(string Ip, bool InWhiteList)
{
    public string Label => InWhiteList ? $"{Ip}（校园网）" : $"{Ip}（校外网）";
}

/// <summary>校园网状态：图书馆公开接口查询出口 IP 与校内白名单，5 分钟缓存。</summary>
public static class IpStatusService
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static CampusNetworkStatus? _cached;
    private static DateTimeOffset _cachedAt = DateTimeOffset.MinValue;

    public static async Task<CampusNetworkStatus?> FetchAsync(bool force = false)
    {
        await Gate.WaitAsync();
        try
        {
            if (!force && _cached is not null &&
                DateTimeOffset.UtcNow - _cachedAt < TimeSpan.FromMinutes(5))
                return _cached;
        }
        finally
        {
            Gate.Release();
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                "https://lib.chd.edu.cn/entry/user/getUserIpAndCheck");
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = await Client.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;
            var body = await response.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Object) return null;
            if (!data.TryGetProperty("ip", out var ipElement) || ipElement.ValueKind != JsonValueKind.String)
                return null;
            if (!data.TryGetProperty("inWhiteList", out var whiteElement) ||
                whiteElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            var ip = (ipElement.GetString() ?? string.Empty).Trim();
            if (ip.Length == 0) return null;
            var status = new CampusNetworkStatus(ip, whiteElement.GetBoolean());
            await Gate.WaitAsync();
            try
            {
                _cached = status;
                _cachedAt = DateTimeOffset.UtcNow;
            }
            finally
            {
                Gate.Release();
            }
            return status;
        }
        catch
        {
            return null;
        }
    }
}
