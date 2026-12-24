using System.Net;
using System.Text.Json;
using MyChu_WinUI.Features.TronclassRollcall;

internal static class TransportTests
{
    public static async Task RunAsync()
    {
        var scenarios = new (int Status, string Body, RollcallFailure? Failure)[]
        {
            (200, "{}", null), (200, "", null), (200, "{\"success\":true}", null),
            (200, "{\"success\":false}", RollcallFailure.Rejected),
            (200, "{\"status\":\"ended\"}", RollcallFailure.Ended),
            (200, "broken", RollcallFailure.Uncertain), (200, "[]", RollcallFailure.Uncertain),
            (401, "", RollcallFailure.Authentication), (403, "", RollcallFailure.Authentication),
            (302, "", RollcallFailure.Authentication), (410, "", RollcallFailure.Ended),
            (500, "error", RollcallFailure.Uncertain), (400, "{}", RollcallFailure.Rejected),
        };
        foreach (var scenario in scenarios)
        {
            var handler = new FakeHandler(async request =>
            {
                if (request.Method != HttpMethod.Put || request.RequestUri?.AbsoluteUri !=
                    "https://course-online.chd.edu.cn/api/rollcall/123/answer_number_rollcall") throw new Exception("Wrong target");
                if (!request.Headers.TryGetValues("Cookie", out var c) || c.Single() != "session=fixture") throw new Exception("Wrong cookie");
                var payload = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync());
                if (payload.GetProperty("numberCode").GetString() != "0123") throw new Exception("Code changed");
                return new HttpResponseMessage((HttpStatusCode)scenario.Status) { Content = new StringContent(scenario.Body) };
            });
            using var http = new HttpClient(handler);
            var service = new RollcallHttpClient(http);
            RollcallFailure? actual = null;
            try
            {
                var response = await service.RequestAsync("session=fixture", "PUT",
                    "/api/rollcall/123/answer_number_rollcall", new { numberCode = "0123", deviceId = "fixture" }, default);
                RollcallProtocol.ValidateAnswer(response);
            }
            catch (RollcallException error) { actual = error.Failure; }
            if (actual != scenario.Failure || handler.Calls != 1) throw new Exception("Unexpected status or replayed PUT");
        }
        foreach (var error in new Exception[] { new HttpRequestException("fixture"), new TaskCanceledException("fixture") })
        {
            var handler = new FakeHandler(_ => throw error);
            using var http = new HttpClient(handler);
            var service = new RollcallHttpClient(http);
            try { await service.RequestAsync("session=fixture", "PUT", "/api/rollcall/123/answer_qr_rollcall", new { data = "fixture" }, default); throw new Exception("Write ambiguity lost"); }
            catch (RollcallException e) when (e.Failure == RollcallFailure.Uncertain) { }
            if (handler.Calls != 1) throw new Exception("Write retried");
        }
        Console.WriteLine("TRANSPORT RESULT: 15 passed; HTTP handlers injected, zero network calls, every PUT single-shot.");
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return send(request);
        }
    }
}
