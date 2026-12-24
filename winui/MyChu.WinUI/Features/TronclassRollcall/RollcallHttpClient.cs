using System.Text;
using System.Text.Json;

namespace MyChu_WinUI.Features.TronclassRollcall;

/// <summary>Single-shot transport: never retries a PUT, including ambiguous network/response failures.</summary>
public sealed class RollcallHttpClient
{
    private readonly HttpClient _client;
    private static readonly HttpClient SharedClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
    }) { Timeout = TimeSpan.FromSeconds(12) };

    public RollcallHttpClient(HttpClient? client = null) => _client = client ?? SharedClient;

    public async Task<JsonElement?> RequestAsync(string cookie, string method, string path,
        object? body, CancellationToken token)
    {
        var answer = method == "PUT";
        if (method is not ("GET" or "PUT") || !path.StartsWith("/api/", StringComparison.Ordinal) ||
            path.Contains("..", StringComparison.Ordinal) || path.Contains('?') || path.Contains('#'))
            throw new RollcallException(RollcallFailure.Rejected);
        if (string.IsNullOrWhiteSpace(cookie)) throw new RollcallException(RollcallFailure.Authentication);
        using var request = new HttpRequestMessage(new HttpMethod(method), "https://course-online.chd.edu.cn" + path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Linux; Android 6.0; Nexus 5 Build/MRA58N) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Mobile Safari/537.36 TronClass/Common");
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        try
        {
            using var response = await _client.SendAsync(request, token);
            var text = await response.Content.ReadAsStringAsync(token);
            return RollcallProtocol.DecodeResponse((int)response.StatusCode, text, answer);
        }
        catch (HttpRequestException)
        {
            throw new RollcallException(answer ? RollcallFailure.Uncertain : RollcallFailure.Network);
        }
        catch (OperationCanceledException)
        {
            // A cancelled write could already have reached the server.
            if (answer) throw new RollcallException(RollcallFailure.Uncertain);
            token.ThrowIfCancellationRequested();
            throw new RollcallException(RollcallFailure.Network);
        }
    }
}
