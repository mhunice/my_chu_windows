using System.Text.Json;
using MyChu_WinUI.Features.TronclassRollcall;

await TransportTests.RunAsync();
var passed = 0;
var failed = 0;
void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e}"); }
}
void Check(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
void Failure(RollcallFailure expected, Action body)
{
    try { body(); } catch (RollcallException e) { Check(e.Failure == expected); return; }
    throw new Exception($"Expected {expected}");
}
JsonElement Element(string json) { using var d = JsonDocument.Parse(json); return d.RootElement.Clone(); }
var item = new RollcallItem("123", "456", "课程", RollcallType.Qr);
string Pack(string p) => "/j?p=" + Uri.EscapeDataString(p);
string Plain(string p) => "/j?_p=" + Uri.EscapeDataString(p);
void QrData(string raw, string expected)
{
    var qr = RollcallProtocol.DecodeQr(raw, item);
    Check(qr.FailureMessage is null && qr.Qr is not null);
    Check(JsonSerializer.Serialize(qr.Qr!.Data) == expected);
}
void BadQr(string raw) { var qr = RollcallProtocol.DecodeQr(raw, item); Check(qr.Qr is null && !string.IsNullOrEmpty(qr.FailureMessage)); }

foreach (var (input, expected) in new (object?, string?)[]
{
    (null,null), ("000123","123"), (123,"123"), (123L,"123"), ("0",null), (0,null), (-1,null),
    ("+1",null), (" 1",null), ("1\n",null), ("1.0",null), (true,null), (1.0,null),
    ("9223372036854775807","9223372036854775807"), ("9223372036854775808",null),
    (Element("\"0001\""),"1"), (Element("1"),"1"), (Element("1.0"),null), (Element("true"),null),
}) Test($"Identifier {JsonSerializer.Serialize(input)}", () => Check(RollcallProtocol.Identifier(input) == expected));

string Row(string extras = "", string id = "123", string source = "qr") =>
    "{\"rollcall_status\":\"in_progress\",\"status\":\"absent\",\"rollcall_id\":" + id + ",\"course_id\":\"00456\",\"course_title\":\"  课程  \",\"source\":\"" + source + "\"" + extras + "}";
string Rows(params string[] rows) => "{\"rollcalls\":[" + string.Join(',', rows) + "]}";
Test("active canonical ids, title, duplicate first", () =>
{
    var rows = RollcallProtocol.ParseActive(Rows(Row(",\"is_expired\":false", "\"00123\""), Row(",\"is_expired\":false", "123", "number")));
    Check(rows.Count == 1 && rows[0] == item);
});
foreach (var expired in new[] { "", ",\"is_expired\":true", ",\"is_expired\":null", ",\"is_expired\":\"false\"", ",\"is_expired\":0" })
    Test("active strict expired " + expired, () => Check(RollcallProtocol.ParseActive(Rows(Row(expired))).Count == 0));
foreach (var source in new[] { "number", "qr", "radar", "other" })
    Test("active type " + source, () => Check(RollcallProtocol.ParseActive(Rows(Row(",\"is_expired\":false", source: source)))[0].Type == (source switch { "number" => RollcallType.Number, "qr" => RollcallType.Qr, "radar" => RollcallType.Radar, _ => RollcallType.Unknown })));
foreach (var json in new[] { "bad", "null", "[]", "{}", "{\"rollcalls\":{}}", Rows("null"), Rows(Row(",\"is_expired\":false", "0")), Rows(Row(",\"is_expired\":false", "true")) })
    Test("active invalid " + json, () => Failure(RollcallFailure.InvalidResponse, () => RollcallProtocol.ParseActive(json)));
Test("active inactive ignored before ids", () => Check(RollcallProtocol.ParseActive(Rows("{\"rollcall_status\":\"ended\"}")).Count == 0));
Test("active exact status", () => Check(RollcallProtocol.ParseActive(Rows(Row(",\"is_expired\":false").Replace("in_progress", " in_progress"))).Count == 0));
Test("active nonstring title", () => Check(RollcallProtocol.ParseActive(Rows(Row(",\"is_expired\":false").Replace("\"  课程  \"", "123")))[0].CourseTitle == ""));

foreach (var answer in new[] { false, true })
{
    foreach (var status in new[] { 301, 302, 399, 401, 403 })
        Test($"HTTP auth {status} {answer}", () => Failure(RollcallFailure.Authentication, () => RollcallProtocol.DecodeResponse(status, "", answer)));
    Test($"HTML auth {answer}", () => Failure(RollcallFailure.Authentication, () => RollcallProtocol.DecodeResponse(200, " \n<html>", answer)));
    Test($"HTTP 410 {answer}", () => Failure(RollcallFailure.Ended, () => RollcallProtocol.DecodeResponse(410, "bad", answer)));
    foreach (var status in new[] { 201, 400, 404, 429, 500, 503 })
        foreach (var body in new[] { "bad", "[]", "{}", "" })
            Test($"HTTP classification {status} {answer} {body}", () => Failure(!answer ? RollcallFailure.Network : status >= 500 ? RollcallFailure.Uncertain : RollcallFailure.Rejected, () => RollcallProtocol.DecodeResponse(status, body, answer)));
    foreach (var body in new[] { "bad", "[]", "null", "1", "true", "\"text\"" })
        Test($"HTTP 200 invalid {answer} {body}", () => Failure(answer ? RollcallFailure.Uncertain : RollcallFailure.InvalidResponse, () => RollcallProtocol.DecodeResponse(200, body, answer)));
}
Test("empty answer", () => { Check(RollcallProtocol.DecodeResponse(200, " \n", true) is null); RollcallProtocol.ValidateAnswer(null); });
Test("empty fetch invalid", () => Failure(RollcallFailure.InvalidResponse, () => RollcallProtocol.DecodeResponse(200, " ", false)));
Test("response cloned", () => { var root = RollcallProtocol.DecodeResponse(200, "{\"ok\":true}", true); GC.Collect(); Check(root!.Value.GetProperty("ok").GetBoolean()); });
foreach (var json in new[] { "{}", "{\"success\":true}", "{\"ok\":true}", "{\"success\":null,\"ok\":\"false\"}", "{\"error\":false}", "{\"error\":null}", "{\"error\":\"\"}", "{\"status\":\"success\"}" })
    Test("answer accepted " + json, () => RollcallProtocol.ValidateAnswer(Element(json)));
foreach (var json in new[] { "{\"success\":false}", "{\"ok\":false}", "{\"status\":false}", "{\"error\":0}", "{\"error\":[]}", "{\"error\":{}}", "{\"error\":true}", "{\"status\":\"INVALID code\"}", "{\"status\":\"denied\"}", "{\"status\":\"wrong\"}", "{\"status\":\"Failed\"}", "{\"status\":\"error\"}" })
    Test("answer rejected " + json, () => Failure(RollcallFailure.Rejected, () => RollcallProtocol.ValidateAnswer(Element(json))));
foreach (var json in new[] { "[]", "null", "false" })
    Test("validate nonmap " + json, () => Failure(RollcallFailure.Uncertain, () => RollcallProtocol.ValidateAnswer(Element(json))));
foreach (var json in new[] { "{\"rollcall_status\":\"ended\"}", "{\"status\":\"expired\"}", "{\"status\":\"closed\"}", "{\"status\":\"finished\"}", "{\"error\":\"rollcall_ended\"}", "{\"error\":\"rollcall_expired\"}", "{\"is_expired\":true}", "{\"rollcall_status\":null,\"status\":\"ended\"}" })
{
    Test("ended decode " + json, () => Failure(RollcallFailure.Ended, () => RollcallProtocol.DecodeResponse(400, json, true)));
    Test("ended validate " + json, () => Failure(RollcallFailure.Ended, () => RollcallProtocol.ValidateAnswer(Element(json))));
}
Test("rollcall status null-coalescing not empty fallback", () => RollcallProtocol.ValidateAnswer(Element("{\"rollcall_status\":\"\",\"status\":\"ended\"}")));
foreach (var data in new[] { "\"payload\"", "42", "false", "true", "{}", "[]", "{\"x\":[1,true]}", "0", "1.25", "\" \"" })
    Test("QR data JSON type " + data, () => QrData("{\"data\":" + data + "}", data));
Test("QR ids normalized", () => QrData("{\"data\":1,\"rollcallId\":\"00123\",\"courseId\":456}", "1"));
foreach (var raw in new[] { "{}", "{\"data\":null}", "{\"data\":\"\"}", "{bad", "{\"data\":1,\"rollcallId\":124}", "{\"data\":1,\"courseId\":true}", "{\"data\":1,\"rollcallId\":123.0}" })
    Test("QR invalid " + raw, () => BadQr(raw));
foreach (var prefix in new[] { "/j", "/scanner-jumper", "https://course-online.chd.edu.cn/j", "https://course-online.chd.edu.cn:443/j" })
    Test("QR URL " + prefix, () => QrData(prefix + "?_p=" + Uri.EscapeDataString("{\"data\":false}"), "false"));
foreach (var raw in new[] { "https://evil.invalid/j", "//course-online.chd.edu.cn/j", "http://course-online.chd.edu.cn/j", "https://course-online.chd.edu.cn:444/j", "https://a@course-online.chd.edu.cn/j", "/j#", "/j#frag", "/other", "j", "file:///j", "javascript:alert(1)", "/j\\x" })
    Test("QR rejects URL " + raw, () => BadQr(raw));
Test("QR plus query decode", () => QrData("/j?_p=%7B%22data%22%3A%22a+b%22%7D", "\"a b\""));
foreach (var plain in new[] { "bad", "[]", "null", "{}" })
    Test("QR plain fallback " + plain, () => QrData(Plain(plain) + "&p=3~ok", "\"ok\""));
Test("QR valid plain wins", () => QrData(Plain("{\"data\":1}") + "&p=bad", "1"));
Test("QR nonempty plain missing data no fallback", () => BadQr(Plain("{\"x\":1}") + "&p=3~ok"));
foreach (var (packed, expected) in new[]
{
    ("3~hello", "\"hello\""), ("3~\u001a1", "true"), ("3~\u001a0", "false"),
    ("3~\u001a2", "\"classroom-exam\""), ("3~\u001a3", "\"feedback\""), ("3~\u001a4", "\"vote\""),
    ("3~\u001a9", "\"\\u001A9\""), ("3~\u0010z", "35"), ("3~\u001010", "36"),
    ("3~\u0010a.b", "10.11"), ("3~\u0010-Z", "-35"), ("3~\u0010+Z", "35"),
    ("3~a\u001fb\u001ec", "\"a~b!c\""), ("!3~ok!!", "\"ok\""),
    ("0~\u0010co!4~\u00103f!3~ok", "\"ok\""),
}) Test("QR packed " + JsonSerializer.Serialize(packed), () => QrData(Pack(packed), expected));
Test("QR base36 a aliases joinCourse duplicate", () => BadQr(Pack("3~ok!a~x!joinCourse~y")));
Test("QR uppercase A aliases joinCourse duplicate", () => BadQr(Pack("3~ok!A~x!joinCourse~y")));
Test("QR unknown literal key", () => QrData(Pack("zzz~x!3~ok"), "\"ok\""));
foreach (var p in new[] { "", "bad", "3~ok!data~bad", "3~\u0010", "3~\u0010a.b.c", "3~\u0010?", "3~\u0010zzzzzzzzzzzzzzzzzzzz", "3~\u0010a.", "3~\u0010.1", "3~\u0010a.-1", "0~999!3~ok" })
    Test("QR bad packed " + JsonSerializer.Serialize(p), () => BadQr(Pack(p)));
Test("models messages and labels", () =>
{
    foreach (var f in Enum.GetValues<RollcallFailure>()) Check(new RollcallException(f).Message == RollcallException.MessageFor(f));
    Check(RollcallException.MessageFor((RollcallFailure)999).Length > 0);
    foreach (var t in Enum.GetValues<RollcallType>()) Check(new RollcallItem("1", "2", "", t).TypeLabel.Length > 0);
});
Console.WriteLine($"RESULT: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
