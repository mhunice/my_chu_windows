using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MyChu_WinUI.Features.DormElectricity;

// Default is offline; live read-only checks require an explicit --live invocation.
if (args.FirstOrDefault() == "--live") return await LiveProbe.RunAsync(args);
await TransportTests.RunAsync();
PeriodTests.Run();
const string Month = "2026-05";
var passed = 0;
var failed = 0;

void Test(string name, Action action)
{
    try { action(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { failed++; Console.Error.WriteLine($"FAIL {name}: {error}"); }
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected <{expected}>, got <{actual}>");
}

static void Malformed(Action action)
{
    try { action(); }
    catch (DormElectricityException error) when (error.Code == "malformed") { return; }
    throw new Exception("Expected DormElectricityException(malformed)");
}

static string Single(string value) => "'" + value.Replace("\\", "\\\\").Replace("'", "\\'")
    .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "'";
static string ArrayHtml(string name, string json, bool doubleQuote = false) =>
    $"const {name} = ref(JSON.parse({(doubleQuote ? JsonSerializer.Serialize(json) : Single(json))}));";
static DormElectricityResponse DailyResponse(string json, string? declaredMonth = Month) =>
    new((declaredMonth is null ? "" : $"const month = ref('{declaredMonth}');") + ArrayHtml("comments", json), Month);
static ElectricityBill BillJson(string json) => ElectricityParser.Bill(new(json, Month), Month);
static ElectricityBill BillHtml(string fields) => ElectricityParser.Bill(
    new($"const month = ref('{Month}'); const billData = ref({{{fields}}});", Month), Month);
static void BillNumbers(ElectricityBill bill)
{
    Equal(Month, bill.Month); Equal("100", bill.Start); Equal("125.5", bill.End);
    Equal("25.5", bill.Kwh); Equal("13.26", bill.Amount);
}
const string BillFields = "\"qcdl\":100,\"qmdl\":\"125.5\",\"ydl\":25.5,\"ydje\":\"13.26\"";

Test("meters: strings, integer, dedup, pipeline label and fallback", () =>
{
    var result = ElectricityParser.Meters(new(ArrayHtml("data", """
        [{"comAddress":" 0012345678 ","PipLineName":"线路（照明）"},
         {"comAddress":"0012345678","PipLineName":false},
         {"comAddress":1234567890,"PipLineName":"动力"},
         {"comAddress":"1234567891","PipLineName":null}]
        """)));
    Equal(3, result.Count); Equal("0012345678", result[0].Id); Equal("照明", result[0].Name);
    Equal("动力", result[1].Name); Equal<string?>(null, result[2].Name);
});
Test("meters: empty array", () => Equal(0, ElectricityParser.Meters(new(ArrayHtml("data", "[]"))).Count));
Test("meters: parenthesized English label", () => Equal("AC", ElectricityParser.Meters(
    new(ArrayHtml("data", """[{"comAddress":"12345678","PipLineName":"line (AC)"}]""")))[0].Name));
foreach (var json in new[]
{
    "{}", "null", "[null]", "[1]", "[{}]", """[{"comAddress":true}]""",
    """[{"comAddress":12345678.0}]""", """[{"comAddress":1e8}]""",
    """[{"comAddress":"1234567"}]""", """[{"comAddress":"123456789012345678901234567890123"}]""",
    """[{"comAddress":"12345678","PipLineName":{}}]""",
    """[{"comAddress":"12345678","PipLineName":true}]""",
})
{
    var fixture = json;
    Test("meters malformed: " + fixture, () => Malformed(() => ElectricityParser.Meters(new(ArrayHtml("data", fixture)))));
}
Test("meters: double quoted JSON literal", () => Equal("12345678", ElectricityParser.Meters(
    new(ArrayHtml("data", """[{"comAddress":"12345678"}]""", true)))[0].Id));
Test("meters: escaped apostrophe cannot terminate literal", () => Equal("O'Brien", ElectricityParser.Meters(
    new(ArrayHtml("data", """[{"comAddress":"12345678","PipLineName":"O'Brien"}]""")))[0].Name));
Test("meters: identifier boundary", () => Malformed(() => ElectricityParser.Meters(new(ArrayHtml("metadata", "[]")))));
Test("meters: preserve upstream message", () =>
{
    try { ElectricityParser.Meters(new("errorApp; const errorMessage = ref('暂时\\'不可用');")); }
    catch (DormElectricityException error) { Equal("upstream:暂时'不可用", error.Code); return; }
    throw new Exception("Expected upstream error");
});

Test("balance: all real fields, trim, negative, deterministic timestamp", () =>
{
    var now = new DateTime(2026, 5, 10, 12, 30, 0);
    var result = ElectricityParser.Balance(new("""
        const yffye = ref(' 12.50 '); let zye = ref("-1.25"); var zydl = ref('23.5');
        const bzdye = ref('0'); const dbzt = ref(' 正常 ');
        const cbsj = ref('2026-05-10 12:00'); const chargeType = ref('预付费');
        """), now);
    Equal("12.50", result.Prepaid); Equal("-1.25", result.Total); Equal("23.5", result.TotalKwh);
    Equal("0", result.Subsidy); Equal("正常", result.Status);
    Equal("2026-05-10 12:00", result.ReadingTime); Equal("预付费", result.ChargeType); Equal(now, result.FetchedAt);
});
Test("balance: escaped quote, Unicode, newline and backslash", () =>
{
    var result = ElectricityParser.Balance(new("""
        const zye = ref('1'); const dbzt = ref('O\'Brien \u6b63\u5e38');
        const cbsj = ref("line\n2"); const chargeType = ref('a\\b\/c\tend');
        """));
    Equal("O'Brien 正常", result.Status); Equal("line\n2", result.ReadingTime); Equal("a\\b/c\tend", result.ChargeType);
});
foreach (var sentinel in new[] { "", "null", "UNDEFINED", " None ", "--", "---" })
{
    Test("balance sentinel: <" + sentinel + ">", () =>
    {
        var result = ElectricityParser.Balance(new($"const zye = ref('0'); const yffye = ref('{sentinel}');"));
        Equal<string?>(null, result.Prepaid);
    });
}
foreach (var value in new[] { "NaN", "Infinity", "-Infinity", "1e999", "one", "1,000", new string('1', 101) })
{
    Test("balance invalid numeric: " + value, () => Malformed(() => ElectricityParser.Balance(new($"const zye = ref('{value}');"))));
}
Test("balance missing all numeric fields", () => Malformed(() => ElectricityParser.Balance(new("const dbzt = ref('正常');"))));
Test("balance repeated refs: last wins", () => Equal("2", ElectricityParser.Balance(new("const zye=ref('1'); const zye=ref('2');")).Total));
Test("balance upstream default error", () =>
{
    try { ElectricityParser.Balance(new("errorApp")); }
    catch (DormElectricityException error) { Equal("upstream:服务器断开", error.Code); return; }
    throw new Exception("Expected upstream error");
});

Test("bill: flat JSON nonempty numeric fields", () => BillNumbers(BillJson("{" + BillFields + "}")));
foreach (var wrapper in new[] { "billData", "billdata", "bill", "data" })
{
    Test("bill: JSON wrapper " + wrapper, () => BillNumbers(BillJson("{\"" + wrapper + "\":{" + BillFields + "}}")));
    Test("bill: stringified wrapper " + wrapper, () => BillNumbers(BillJson(JsonSerializer.Serialize(
        new Dictionary<string, object> { [wrapper] = "{" + BillFields + "}" }))));
}
Test("bill: nested JSON with month at all levels", () => BillNumbers(BillJson(
    "{\"month\":\"2026-05\",\"data\":{\"month\":\"2026-05\",\"billData\":{" + BillFields + "}}}")));
Test("bill: null wrapper falls through", () => BillNumbers(BillJson("{\"billData\":null,\"data\":{" + BillFields + "}}")));
Test("bill: HTML single/double/unquoted keys preserve decimal strings", () => BillNumbers(BillHtml(
    "qcdl: '100', \"qmdl\": '125.5', 'ydl': 25.5, ydje: \"13.26\"")));
Test("bill: HTML whitespace, null and sentinels", () =>
{
    var result = BillHtml("qcdl:null, qmdl:'--', ydl:' 2.50 ', ydje:'0',");
    Equal<string?>(null, result.Start); Equal<string?>(null, result.End); Equal("2.50", result.Kwh); Equal("0", result.Amount);
});
Test("bill: escaped braces and apostrophes in non-numeric literal", () => Equal("2", BillHtml(
    "note: 'brace } and O\\'Brien', ydl:'2'").Kwh));
Test("bill: JSON null numbers", () => Equal<string?>(null, BillJson("{\"ydl\":null}").Kwh));
Test("bill: duplicate JSON keys retain last value like Dart maps", () => Equal("2", BillJson("{\"ydl\":1,\"ydl\":2}").Kwh));
foreach (var json in new[]
{
    "{", "{}", "{\"data\":[]}", "{\"data\":true}", "{\"data\":\"not-json\"}",
    "{\"ydl\":true}", "{\"ydl\":{}}", "{\"ydl\":\"NaN\"}", "{\"ydl\":\"1e999\"}",
    "{\"month\":\"2026-04\",\"ydl\":1}", "{\"data\":{\"month\":\"2026-04\",\"ydl\":1}}",
    "{\"month\":{},\"ydl\":1}", "{\"billData\":false,\"data\":{\"ydl\":1}}",
})
{
    var fixture = json;
    Test("bill malformed JSON: " + fixture, () => Malformed(() => BillJson(fixture)));
}
foreach (var fields in new[] { "", "ydl: true", "ydl: 'NaN'", "ydl: 1+2", "ydl: run()", "ydl: {}", "ydl: []", "ydl: 'bad\\x'", "ydl: 'unterminated", "ydl:1 garbage" })
{
    var fixture = fields;
    Test("bill malformed HTML: " + fixture, () => Malformed(() => BillHtml(fixture)));
}
Test("bill: missing HTML month rejected", () => Malformed(() => ElectricityParser.Bill(new("const billData=ref({ydl:1});", Month), Month)));
Test("bill: mismatched HTML month rejected", () => Malformed(() => ElectricityParser.Bill(new("const month=ref('2026-04');const billData=ref({ydl:1});", Month), Month)));
Test("bill: response month required", () => Malformed(() => ElectricityParser.Bill(new("{\"ydl\":1}"), Month)));
Test("bill: response month isolation", () => Malformed(() => ElectricityParser.Bill(new("{\"ydl\":1}", "2026-04"), Month)));
Test("bill: excessive envelope nesting", () => Malformed(() => BillJson("{\"data\":{\"data\":{\"data\":{\"data\":{\"data\":{\"data\":{\"ydl\":1}}}}}}}")));

Test("daily: correct upstream fields, descending and nonempty chart numbers", () =>
{
    var result = ElectricityParser.Daily(DailyResponse("""
        [{"sj":"20260501","ydl":"2.50","ydje":1.30,"kwh":"999","kje":"999"},
         {"sj":"2026-05-03","ydl":3.5,"ydje":"1.82"},
         {"sj":20260502,"ydl":"0","ydje":"0"}]
        """), Month);
    Equal(3, result.Count); Equal(new DateTime(2026, 5, 3), result[0].Date);
    Equal(new DateTime(2026, 5, 1), result[2].Date); Equal("2.50", result[2].Kwh); Equal("1.30", result[2].Amount);
    var chart = result.Select(row => double.Parse(row.Kwh!, CultureInfo.InvariantCulture)).ToArray();
    Equal(3, chart.Length); Equal(6d, chart.Sum());
    Equal(25.5d, double.Parse(BillJson("{" + BillFields + "}").Kwh!, CultureInfo.InvariantCulture));
});
Test("daily: absent declared month allowed when every row belongs to requested month", () => Equal(1,
    ElectricityParser.Daily(DailyResponse("[{\"sj\":\"20260501\",\"ydl\":1}]", null), Month).Count));
Test("daily: missing and null numbers remain missing", () =>
{
    var row = ElectricityParser.Daily(DailyResponse("[{\"sj\":\"20260501\",\"ydl\":null,\"ydje\":\"--\"}]"), Month)[0];
    Equal<string?>(null, row.Kwh); Equal<string?>(null, row.Amount);
});
Test("daily: empty list", () => Equal(0, ElectricityParser.Daily(DailyResponse("[]"), Month).Count));
foreach (var json in new[]
{
    "{}", "null", "[null]", "[1]", "[{}]", "[{\"sj\":true}]", "[{\"sj\":\"2026051\"}]",
    "[{\"sj\":\"20260532\"}]", "[{\"sj\":\"20260229\"}]", "[{\"sj\":\"20261301\"}]",
    "[{\"sj\":\"20260001\"}]", "[{\"sj\":\"00000501\"}]", "[{\"sj\":\"20260430\"}]",
    "[{\"sj\":\"20260601\"}]", "[{\"sj\":\"20260501\"},{\"sj\":\"2026-05-01\"}]",
    "[{\"sj\":\"20260501\",\"ydl\":true}]", "[{\"sj\":\"20260501\",\"ydje\":\"Infinity\"}]",
})
{
    var fixture = json;
    Test("daily malformed: " + fixture, () => Malformed(() => ElectricityParser.Daily(DailyResponse(fixture), Month)));
}
Test("daily: response month isolation", () => Malformed(() => ElectricityParser.Daily(new(ArrayHtml("comments", "[]"), "2026-04"), Month)));
Test("daily: missing response month", () => Malformed(() => ElectricityParser.Daily(new(ArrayHtml("comments", "[]")), Month)));
Test("daily: HTML month isolation", () => Malformed(() => ElectricityParser.Daily(DailyResponse("[]", "2026-04"), Month)));
Test("daily: leap day accepted", () => Equal(new DateTime(2024, 2, 29), ElectricityParser.Daily(
    new(ArrayHtml("comments", "[{\"sj\":\"20240229\",\"ydl\":1}]"), "2024-02"), "2024-02")[0].Date));

foreach (var body in new[]
{
    "", "const zye=ref('unterminated)", "const zye=ref('1\\q')", "const zye=ref('\\uZZZZ')",
    "const zye=ref('\\u123')", "const zye=ref(\"\\uZZZZ\")", "const zye=ref('1' + run())",
})
{
    var fixture = body;
    Test("literal malformed balance: " + fixture, () => Malformed(() => ElectricityParser.Balance(new(fixture))));
}
Test("literal: no JSON double-unescape", () => Malformed(() => ElectricityParser.Meters(
    new(ArrayHtml("data", "[{\\\"comAddress\\\":\\\"12345678\\\"}]")))));
Test("literal: long unterminated escaped input has bounded matching", () =>
{
    var watch = Stopwatch.StartNew();
    var body = "const zye=ref('" + string.Concat(Enumerable.Repeat("\\'", 150_000));
    Malformed(() => ElectricityParser.Balance(new(body)));
    Malformed(() => ElectricityParser.Meters(new("const data=ref(JSON.parse('" + new string('x', 300_000))));
    Malformed(() => BillHtml("ydl:'" + new string('x', 300_000)));
    if (watch.Elapsed > TimeSpan.FromSeconds(10)) throw new Exception($"Literal matching took {watch.Elapsed}");
});
Test("numeric parsing does not depend on current culture", () =>
{
    var original = CultureInfo.CurrentCulture;
    try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE"); BillNumbers(BillJson("{" + BillFields + "}")); }
    finally { CultureInfo.CurrentCulture = original; }
});

Console.WriteLine($"RESULT: {passed} passed, {failed} failed. Offline parser fixtures; zero business API calls.");
return failed == 0 ? 0 : 1;
