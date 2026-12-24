using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.DormElectricity;

public enum DormQueryKind { Balance, Bill, Daily }

public sealed class DormElectricityException(string code) : Exception(MessageFor(code))
{
    public string Code { get; } = code;
    public static string MessageFor(string code) => code switch
    {
        "cancelled" => "查询已取消，请重试。",
        "empty" => "该房间暂未查到电表，请核对所选宿舍。",
        "session" => "电费会话初始化失败，请重试。",
        "storage" => "记录未能保存到本机，请重试。",
        "network" => "电费服务连接失败或超时，请重试。",
        "server" => "电费服务返回异常，本次查询未完成。",
        _ when code.StartsWith("upstream:", StringComparison.Ordinal) =>
            "本次查询未完成：" + code[9..],
        _ => "电费数据格式异常，本次查询未完成。",
    };
}

public sealed record ElectricityMeter(string Id, string? Name)
{
    public string DisplayName => Name is null ? Id : $"{Name} · {Id[^4..]}";
}
public sealed record ElectricityBalance(string? Total, string? Prepaid, string? Subsidy,
    string? TotalKwh, string? Status, string? ReadingTime, string? ChargeType, DateTime FetchedAt);
public sealed record ElectricityBill(string Month, string? Start, string? End, string? Kwh, string? Amount);
public sealed record ElectricityDailyUsage(DateTime Date, string? Kwh, string? Amount);
public sealed record DormElectricityResponse(string Body, string? Month = null);

/// <summary>
/// Faithful transport sequence from lib/services/dorm_electricity_session_service.dart.
/// Each operation owns a fresh anonymous client and cookie jar, unrelated to CAS/WeChat profiles.
/// Entry redirect is consumed but never followed; a bound fresh session is discarded and recreated once.
/// </summary>
public sealed class DormElectricitySessionService
{
    private const string Origin = "http://bd.bdfairy.cn";
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    private readonly Func<HttpMessageHandler> _handlerFactory;

    public DormElectricitySessionService(Func<HttpMessageHandler>? handlerFactory = null)
    {
        _handlerFactory = handlerFactory ?? (() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = RequestTimeout,
        });
    }

    public async Task<ElectricityBalance> QueryBalanceAsync(string meter, CancellationToken cancellationToken)
        => ElectricityParser.Balance(await QueryAsync(meter, DormQueryKind.Balance, null, cancellationToken));
    public async Task<ElectricityBill> QueryBillAsync(string meter, string month, CancellationToken cancellationToken)
        => ElectricityParser.Bill(await QueryAsync(meter, DormQueryKind.Bill, month, cancellationToken), month);
    public async Task<List<ElectricityDailyUsage>> QueryDailyAsync(string meter, string month, CancellationToken cancellationToken)
        => ElectricityParser.Daily(await QueryAsync(meter, DormQueryKind.Daily, month, cancellationToken), month);

    public Task<DormElectricityResponse> ResolveRoomAsync(string roomId, string buildingInfo, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(roomId, @"^\d{24}$") || buildingInfo.Length > 300)
            throw new DormElectricityException("malformed");
        return TransactionAsync(async tx =>
        {
            var selected = Object(await tx.SendAsync("/login", new
            {
                buildingID = roomId,
                buildingInfo,
            }, cancellationToken: cancellationToken));
            if (!ExpectedPath(Text(selected, "href"), "/selectmeter"))
                throw new DormElectricityException("empty");
            return new DormElectricityResponse(await tx.SendAsync("/selectmeter", cancellationToken: cancellationToken));
        }, cancellationToken);
    }

    private Task<DormElectricityResponse> QueryAsync(string meter, DormQueryKind kind, string? month,
        CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(meter, @"^\d{8,32}$") ||
            (kind != DormQueryKind.Balance && (month is null || !Regex.IsMatch(month, @"^\d{4}-(0[1-9]|1[0-2])$"))))
            throw new DormElectricityException("malformed");
        return TransactionAsync(async tx =>
        {
            var selected = Object(await tx.SendAsync("/selectmeter", new
            {
                comAddress = meter, hidType = "电表", room = "",
            }, cancellationToken: cancellationToken));
            if (!ExpectedPath(Text(selected, "url"), "/meter_main"))
                throw new DormElectricityException("empty");
            var balance = await tx.SendAsync("/meter_main", cancellationToken: cancellationToken);
            if (kind == DormQueryKind.Balance) return new DormElectricityResponse(balance);
            if (kind == DormQueryKind.Bill)
            {
                await tx.SendAsync("/electricbill", cancellationToken: cancellationToken);
                return new DormElectricityResponse(await tx.SendAsync("/electricbill",
                    new { month, comAddress = meter }, cancellationToken: cancellationToken), month);
            }
            // Unlike bills, daily reads go directly to /electricdetail after /meter_main.
            return new DormElectricityResponse(await tx.SendAsync("/electricdetail", form: new()
            {
                ["month"] = month!, ["comAddress"] = meter,
            }, cancellationToken: cancellationToken), month);
        }, cancellationToken);
    }

    private async Task<T> TransactionAsync<T>(Func<Transaction, Task<T>> action, CancellationToken token)
    {
        Transaction? tx = null;
        try
        {
            token.ThrowIfCancellationRequested();
            tx = new Transaction(_handlerFactory());
            var area = await tx.SelectAreaAsync(token);
            if (Bound(area))
            {
                await tx.SendAsync("/phonejcbd", new { }, cancellationToken: token);
                tx.Dispose();
                tx = new Transaction(_handlerFactory());
                area = await tx.SelectAreaAsync(token);
                if (Bound(area)) throw new DormElectricityException("session");
            }
            return await action(tx);
        }
        catch (DormElectricityException) { throw; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { throw new DormElectricityException("network"); }
        catch (HttpRequestException) { throw new DormElectricityException("network"); }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            throw new DormElectricityException("malformed");
        }
        finally { tx?.Dispose(); }
    }

    private static bool Bound(JsonElement area) => Text(area, "band") == "1" ||
        Text(area, "data") is "selectmeter" or "selectPhoneMeter" or "meter_main";
    private static bool ExpectedPath(string value, string expected) => value == expected || value == expected[1..];
    private static string Text(JsonElement root, string name) => root.TryGetProperty(name, out var v) ? v.ToString() : "";
    private static JsonElement Object(string body)
    {
        var root = JsonSerializer.Deserialize<JsonElement>(body);
        return root.ValueKind == JsonValueKind.Object ? root : throw new DormElectricityException("malformed");
    }

    private sealed class Transaction : IDisposable
    {
        private readonly HttpClient _client;
        private readonly CookieContainer _cookies = new();
        public Transaction(HttpMessageHandler handler) => _client = new HttpClient(handler) { Timeout = RequestTimeout };
        public void Dispose() => _client.Dispose();

        public async Task<JsonElement> SelectAreaAsync(CancellationToken token)
        {
            // The school id is part of the original entry request, not merely the subsequent POST.
            await SendAsync("/?id=65", cancellationToken: token);
            return Object(await SendAsync("/selectarea", new { areaId = "65", areaName = "长安大学" }, cancellationToken: token));
        }

        public async Task<string> SendAsync(string path, object? json = null, Dictionary<string, string>? form = null,
            CancellationToken cancellationToken = default)
        {
            var uri = new Uri(Origin + path);
            if (uri.Host != "bd.bdfairy.cn" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
                (uri.Query.Length != 0 && uri.Query != "?id=65") ||
                uri.AbsolutePath is not ("/" or "/selectarea" or "/phonejcbd" or "/login" or "/selectmeter" or
                    "/meter_main" or "/electricbill" or "/electricdetail"))
                throw new DormElectricityException("malformed");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            using var request = new HttpRequestMessage(json is null && form is null ? HttpMethod.Get : HttpMethod.Post, uri);
            request.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Linux; Android 12; M2012K11AC Build/SKQ1.211006.001; wv) " +
                "AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/107.0.5304.141 Mobile Safari/537.36 " +
                "XWEB/5169 MMWEBSDK/20220903 MMWEBID/3905 MicroMessenger/8.0.28.2240(0x28001C35) " +
                "WeChat/arm64 Weixin NetType/WIFI Language/zh_CN ABI/arm64");
            request.Headers.TryAddWithoutValidation("X-Requested-With", "com.tencent.mm");
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/html, */*");
            request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            if (json is not null || form is not null) request.Headers.TryAddWithoutValidation("Origin", Origin);
            var referer = uri.AbsolutePath switch
            {
                "/selectarea" => "/selectArea",
                "/phonejcbd" => "/selectPhoneMeter",
                "/login" or "/selectmeter" => "/login",
                "/meter_main" => "/selectmeter",
                "/electricbill" when json is not null => "/electricbill",
                _ => "/meter_main",
            };
            request.Headers.TryAddWithoutValidation("Referer", Origin + referer);
            var cookie = _cookies.GetCookieHeader(uri);
            if (cookie.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", cookie);
            if (json is not null) request.Content = new StringContent(JsonSerializer.Serialize(json, JsonOptions), Encoding.UTF8, "application/json");
            else if (form is not null) request.Content = new FormUrlEncodedContent(form);

            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var entryRedirect = uri.AbsolutePath == "/" && response.StatusCode == HttpStatusCode.Found &&
                response.Headers.Location is { IsAbsoluteUri: true } location && location.Scheme == "https" &&
                location.Host == "open.weixin.qq.com" && location.Port == 443 && location.UserInfo.Length == 0 &&
                location.AbsolutePath == "/connect/oauth2/authorize";
            if (response.StatusCode != HttpStatusCode.OK && !entryRedirect) throw new DormElectricityException("server");
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
                foreach (var value in values) _cookies.SetCookies(uri, value);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int count;
            while ((count = await stream.ReadAsync(chunk, timeout.Token)) > 0)
            {
                if (buffer.Length + count > MaxBytes) throw new DormElectricityException("malformed");
                buffer.Write(chunk, 0, count);
            }
            return Encoding.UTF8.GetString(buffer.ToArray()).TrimStart('\uFEFF');
        }
    }
}
