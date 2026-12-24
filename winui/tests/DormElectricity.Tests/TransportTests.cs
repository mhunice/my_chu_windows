// Synthetic transport fixtures only; meter, room and balance are not real records.
using System.Net;
using System.Text;
using System.Text.Json;
using MyChu_WinUI.Features.DormElectricity;

/// <summary>
/// Runs the complete real transport through injected in-memory handlers only.
/// Every outbound request is matched to an exact scripted step; no sockets exist.
/// </summary>
internal static class TransportTests
{
    private const string Meter = "100000000001";
    private const string Month = "2026-05";
    private const string Origin = "http://bd.bdfairy.cn";
    private const string BalanceHtml = "const zye=ref('100.00'); const zydl=ref('25');";
    private const string OAuth = "https://open.weixin.qq.com/connect/oauth2/authorize?appid=fixture&redirect_uri=fixture";

    public static async Task RunAsync()
    {
        await Case("balance sequence, entry id=65, OAuth not followed, cookie name=value", BalanceAsync);
        await Case("bound session discarded, fresh handler/jar repeats entry", BoundRestartAsync);
        await Case("second bound session stops after one restart", BoundTwiceAsync);
        await Case("room login JSON then GET selectmeter", RoomAsync);
        await Case("bill GET then POST with selected month", BillAsync);
        await Case("daily direct form POST without GET electricbill", DailyAsync);
        await Case("independent calls use fresh anonymous sessions", IndependentSessionsAsync);
        await Case("20 invalid inputs cause zero requests and zero handler construction", InvalidInputsAsync);
        await Case("pre-cancelled operation causes zero requests", CancelledAsync);
        Console.WriteLine("TRANSPORT RESULT: 9 passed, 0 failed; injected handlers only, zero network calls.");
    }

    private static async Task Case(string name, Func<Task> action)
    {
        await action(); // Failures deliberately propagate to the console entry point.
        Console.WriteLine("PASS transport: " + name);
    }

    private static async Task BalanceAsync()
    {
        var handler = new ScriptHandler(
            Entry("sid=entry; Path=/; HttpOnly", redirect: true),
            Area("sid=entry", setCookie: "sid=selected; Path=/; HttpOnly"),
            SelectMeter("sid=selected"),
            Get("/meter_main", "sid=selected", BalanceHtml));
        var service = Service(handler, out var factories);
        var result = await service.QueryBalanceAsync(Meter, default);
        Equal("100.00", result.Total); Equal("25", result.TotalKwh);
        Equal(1, factories()); handler.Complete();
    }

    private static async Task BoundRestartAsync()
    {
        var abandoned = new ScriptHandler(
            Entry("sid=bound; Path=/; HttpOnly"),
            Area("sid=bound", "{\"band\":\"1\"}"),
            Post("/phonejcbd", "sid=bound", "{}", request => Json(request, new())));
        var fresh = new ScriptHandler(
            Entry("sid=fresh; Path=/; HttpOnly", before: () => Equal(true, abandoned.Disposed)),
            Area("sid=fresh"), SelectMeter("sid=fresh"), Get("/meter_main", "sid=fresh", BalanceHtml));
        var service = Service(new[] { abandoned, fresh }, out var factories);
        Equal("100.00", (await service.QueryBalanceAsync(Meter, default)).Total);
        Equal(2, factories()); abandoned.Complete(); fresh.Complete();
    }

    private static async Task BoundTwiceAsync()
    {
        // Bound() also accepts the data marker when no band property is present.
        var first = new ScriptHandler(Entry("sid=one; Path=/"),
            Area("sid=one", "{\"data\":\"selectPhoneMeter\"}"),
            Post("/phonejcbd", "sid=one", "{}", request => Json(request, new())));
        var second = new ScriptHandler(Entry("sid=two; Path=/"),
            Area("sid=two", "{\"data\":\"meter_main\"}"));
        var service = Service(new[] { first, second }, out var factories);
        await Error("session", () => service.QueryBalanceAsync(Meter, default));
        Equal(2, factories()); first.Complete(); second.Complete();
    }

    private static async Task RoomAsync()
    {
        const string room = "000000000000000000000000";
        const string info = "合成校区 > 合成宿舍A > 合成房间001（测试 O'Brien）";
        var meterHtml = "const data=ref(JSON.parse('[{\"comAddress\":\"100000000001\",\"PipLineName\":\"线路（照明）\"}]'));";
        var handler = new ScriptHandler(Entry("sid=room; Path=/"), Area("sid=room"),
            Post("/login", "sid=room", "{\"href\":\"/selectmeter\"}", request => Json(request, new()
            {
                ["buildingID"] = room, ["buildingInfo"] = info,
            })),
            Get("/selectmeter", "sid=room", meterHtml));
        var service = Service(handler, out var factories);
        var response = await service.ResolveRoomAsync(room, info, default);
        var meters = ElectricityParser.Meters(response);
        Equal(Meter, meters.Single().Id); Equal("照明", meters[0].Name);
        Equal(1, factories()); handler.Complete();
    }

    private static async Task BillAsync()
    {
        var handler = new ScriptHandler(Entry("sid=bill; Path=/"), Area("sid=bill"), SelectMeter("sid=bill"),
            Get("/meter_main", "sid=bill", BalanceHtml),
            Get("/electricbill", "sid=bill", "HTML initial bill page"),
            Post("/electricbill", "sid=bill", "{\"month\":\"2026-05\",\"ydl\":25.5,\"ydje\":13.26}", request =>
            {
                Json(request, new() { ["month"] = Month, ["comAddress"] = Meter });
                Equal(Origin + "/electricbill", request.Referer);
            }));
        var service = Service(handler, out var factories);
        var bill = await service.QueryBillAsync(Meter, Month, default);
        Equal(Month, bill.Month); Equal("25.5", bill.Kwh); Equal("13.26", bill.Amount);
        Equal(1, factories()); handler.Complete();
    }

    private static async Task DailyAsync()
    {
        var handler = new ScriptHandler(Entry("sid=daily; Path=/"), Area("sid=daily"), SelectMeter("sid=daily"),
            Get("/meter_main", "sid=daily", BalanceHtml),
            Post("/electricdetail", "sid=daily",
                "const month=ref('2026-05'); const comments=ref(JSON.parse('[{\"sj\":\"20260501\",\"ydl\":2.5,\"ydje\":1.3}]'));", request =>
                {
                    Equal("application/x-www-form-urlencoded", request.MediaType);
                    var form = request.Body.Split('&').Select(pair => pair.Split('=', 2))
                        .ToDictionary(pair => WebUtility.UrlDecode(pair[0]), pair => WebUtility.UrlDecode(pair[1]));
                    Equal(2, form.Count); Equal(Month, form["month"]); Equal(Meter, form["comAddress"]);
                }));
        var service = Service(handler, out var factories);
        var rows = await service.QueryDailyAsync(Meter, Month, default);
        Equal(1, rows.Count); Equal("2.5", rows[0].Kwh); Equal("1.3", rows[0].Amount);
        Equal(1, factories()); handler.Complete();
    }

    private static async Task IndependentSessionsAsync()
    {
        var first = new ScriptHandler(Entry("sid=first; Path=/"), Area("sid=first"),
            SelectMeter("sid=first"), Get("/meter_main", "sid=first", BalanceHtml));
        var second = new ScriptHandler(Entry("sid=second; Path=/", before: () => Equal(true, first.Disposed)),
            Area("sid=second"), SelectMeter("sid=second"), Get("/meter_main", "sid=second", BalanceHtml));
        var service = Service(new[] { first, second }, out var factories);
        await service.QueryBalanceAsync(Meter, default);
        await service.QueryBalanceAsync(Meter, default);
        Equal(2, factories()); first.Complete(); second.Complete();
    }

    private static async Task InvalidInputsAsync()
    {
        var factoryCalls = 0;
        var service = new DormElectricitySessionService(() =>
        {
            factoryCalls++;
            throw new Exception("Invalid input must be rejected before constructing a handler");
        });
        var invalidCalls = 0;
        foreach (var meter in new[] { "", "1234567", new string('1', 33), "abcdefgh", "12345678x", "-12345678", "1234 5678", "12/345678" })
        {
            await Error("malformed", () => service.QueryBalanceAsync(meter, default)); invalidCalls++;
        }
        foreach (var month in new[] { "", "2026-00", "2026-13", "26-05", "2026-5", "2026/05", "2026-05extra", "notMonth" })
        {
            if (invalidCalls % 2 == 0) await Error("malformed", () => service.QueryBillAsync(Meter, month, default));
            else await Error("malformed", () => service.QueryDailyAsync(Meter, month, default));
            invalidCalls++;
        }
        foreach (var room in new[] { "", new string('1', 23), new string('1', 25) })
        {
            await Error("malformed", () => service.ResolveRoomAsync(room, "fixture", default)); invalidCalls++;
        }
        await Error("malformed", () => service.ResolveRoomAsync(new string('1', 24), new string('a', 301), default)); invalidCalls++;
        Equal(20, invalidCalls); Equal(0, factoryCalls);
    }

    private static async Task CancelledAsync()
    {
        var count = 0;
        var service = new DormElectricitySessionService(() => { count++; throw new Exception("Unexpected factory"); });
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        try { await service.QueryBalanceAsync(Meter, cts.Token); }
        catch (OperationCanceledException) { Equal(0, count); return; }
        throw new Exception("Expected cancellation");
    }

    private static DormElectricitySessionService Service(ScriptHandler handler, out Func<int> factories) =>
        Service(new[] { handler }, out factories);

    private static DormElectricitySessionService Service(ScriptHandler[] handlers, out Func<int> factories)
    {
        var count = 0;
        factories = () => count;
        return new DormElectricitySessionService(() =>
        {
            if (count >= handlers.Length) throw new Exception("Unexpected extra handler construction");
            return handlers[count++];
        });
    }

    private static Step Entry(string setCookie, bool redirect = false, Action? before = null) =>
        new(HttpMethod.Get, "/?id=65", request =>
        {
            before?.Invoke(); Equal("", request.Cookie); Equal("", request.Body);
            var response = Response(redirect ? "OAuth fixture, intentionally not followed" : "entry");
            if (redirect) { response.StatusCode = HttpStatusCode.Found; response.Headers.Location = new Uri(OAuth); }
            response.Headers.TryAddWithoutValidation("Set-Cookie", setCookie);
            return response;
        });

    private static Step Area(string cookie, string body = "{\"band\":\"0\",\"data\":\"choose\"}", string? setCookie = null) =>
        new(HttpMethod.Post, "/selectarea", request =>
        {
            Cookie(cookie, request.Cookie);
            Json(request, new() { ["areaId"] = "65", ["areaName"] = "长安大学" });
            Equal(Origin + "/selectArea", request.Referer);
            var response = Response(body);
            if (setCookie is not null) response.Headers.TryAddWithoutValidation("Set-Cookie", setCookie);
            return response;
        });

    private static Step SelectMeter(string cookie) => Post("/selectmeter", cookie,
        "{\"url\":\"/meter_main\"}", request => Json(request,
            new() { ["comAddress"] = Meter, ["hidType"] = "电表", ["room"] = "" }));

    private static Step Get(string path, string cookie, string body) => new(HttpMethod.Get, path, request =>
    {
        Cookie(cookie, request.Cookie); Equal("", request.Body); return Response(body);
    });

    private static Step Post(string path, string cookie, string body, Action<Observed> check) => new(HttpMethod.Post, path, request =>
    {
        Cookie(cookie, request.Cookie); Equal(Origin, request.Origin); check(request); return Response(body);
    });

    private static HttpResponseMessage Response(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/html"),
    };

    private static void Json(Observed request, Dictionary<string, string> expected)
    {
        Equal("application/json", request.MediaType);
        using var doc = JsonDocument.Parse(request.Body);
        Equal(expected.Count, doc.RootElement.EnumerateObject().Count());
        foreach (var item in expected) Equal(item.Value, doc.RootElement.GetProperty(item.Key).GetString());
    }

    private static void Cookie(string expected, string actual)
    {
        // An HTTP Cookie request must contain only name=value pairs, never Set-Cookie attributes.
        Equal(expected, actual);
        foreach (var forbidden in new[] { "Path=", "HttpOnly", "SameSite", "Expires=", "$Path", "$Version" })
            if (actual.Contains(forbidden, StringComparison.OrdinalIgnoreCase)) throw new Exception("Leaked cookie attribute: " + actual);
    }

    private static async Task Error(string code, Func<Task> action)
    {
        try { await action(); }
        catch (DormElectricityException error) { Equal(code, error.Code); return; }
        throw new Exception("Expected DormElectricityException(" + code + ")");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected <{expected}>, got <{actual}>");
    }

    private sealed record Step(HttpMethod Method, string Path, Func<Observed, HttpResponseMessage> Respond);
    private sealed record Observed(string Body, string Cookie, string MediaType, string Origin, string Referer);

    private sealed class ScriptHandler(params Step[] steps) : HttpMessageHandler
    {
        private int _index;
        public bool Disposed { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Disposed) throw new Exception("Request sent through disposed session handler");
            if (_index >= steps.Length) throw new Exception("Unexpected extra request: " + request.RequestUri);
            var step = steps[_index++];
            var uri = request.RequestUri ?? throw new Exception("Missing request URI");
            Equal(Origin, uri.GetLeftPart(UriPartial.Authority)); // OAuth/other hosts cannot be contacted.
            Equal(step.Method, request.Method); Equal(step.Path, uri.PathAndQuery);
            Equal("com.tencent.mm", Header(request, "X-Requested-With"));
            if (!Header(request, "User-Agent").Contains("MicroMessenger/", StringComparison.Ordinal))
                throw new Exception("Missing upstream User-Agent");
            var observed = new Observed(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken),
                Header(request, "Cookie"), request.Content?.Headers.ContentType?.MediaType ?? "",
                Header(request, "Origin"), Header(request, "Referer"));
            return step.Respond(observed);
        }

        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
        public void Complete() { Equal(steps.Length, _index); Equal(true, Disposed); }
        private static string Header(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values) ? string.Join("; ", values) : "";
    }
}
