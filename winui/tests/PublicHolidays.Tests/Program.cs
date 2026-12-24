using MyChu_WinUI.Features.Home;
using MyChu_WinUI.Services;

var count = 0;
void Check(bool actual, string name)
{
    if (!actual) throw new Exception("FAIL " + name);
    count++;
}

// 解析（对照原版 PublicHolidayParser）
var valid = """
{"year":2026,"days":[{"name":"国庆节","date":"2026-10-01","isOffDay":true},{"name":"国庆节","date":"2026-10-10","isOffDay":false}]}
""";
var parsed = PublicHolidayService.Parse(valid, 2026);
Check(parsed.Count == 2, "parse count");
Check(parsed[0].Name == "国庆节" && parsed[0].IsOffDay && parsed[0].Date == new DateOnly(2026, 10, 1), "parse first day");
Check(!parsed[1].IsOffDay, "parse makeup day");
Check(MaybeThrows(() => PublicHolidayService.Parse("""{"year":2025,"days":[]}""", 2026)), "wrong year rejected");
Check(MaybeThrows(() => PublicHolidayService.Parse("""{"year":2026}""", 2026)), "missing days rejected");
Check(MaybeThrows(() => PublicHolidayService.Parse("""{"year":2026,"days":[{"name":"x","date":"2026-02-30","isOffDay":true}]}""", 2026)), "bad date rejected");
Check(MaybeThrows(() => PublicHolidayService.Parse("""{"year":2026,"days":[{"name":"x","date":"2026-02-01"}]}""", 2026)), "missing flag rejected");

// 焦点条目（对照原版 _loadPublicHolidayItems）
var days = new List<PublicHolidayDay>
{
    new(new DateOnly(2026, 10, 1), "国庆节", true),
    new(new DateOnly(2026, 10, 2), "国庆节", true),
    new(new DateOnly(2026, 10, 10), "国庆节", false),
};
var eve = PublicHolidayFocus.Build(days, new DateTime(2026, 9, 30, 10, 0, 0));
Check(eve.Count == 1 && eve[0].Title == "国庆节假期" && eve[0].Subtitle == "明天开始", "holiday starts tomorrow");
Check(eve[0].Id == "public-holiday:2026-10-01:holiday", "holiday id");
var inHoliday = PublicHolidayFocus.Build(days, new DateTime(2026, 10, 1, 10, 0, 0));
Check(inHoliday.Count == 1 && inHoliday[0].Subtitle == "假期中", "holiday ongoing");
var makeup = PublicHolidayFocus.Build(days, new DateTime(2026, 10, 9, 10, 0, 0));
Check(makeup.Count == 1 && makeup[0].Title == "明日调休上课", "makeup tomorrow");
Check(makeup[0].Subtitle == "国庆节调休 · 星期六", "makeup subtitle weekday");
Check(makeup[0].Id == "public-holiday:2026-10-10:makeup", "makeup id");
var both = PublicHolidayFocus.Build(
[
    new(new DateOnly(2026, 10, 1), "国庆节", true),
    new(new DateOnly(2026, 10, 2), "国庆节", false),
], new DateTime(2026, 10, 1, 10, 0, 0));
Check(both.Count == 1 && both[0].Title == "明日调休上课", "makeup on holiday tomorrow");
Check(PublicHolidayFocus.Build([], new DateTime(2026, 12, 24)).Count == 0, "empty days");
Console.WriteLine($"PUBLIC HOLIDAYS: {count} checks passed");

static bool MaybeThrows(Action action)
{
    try
    {
        action();
        return false;
    }
    catch
    {
        return true;
    }
}
