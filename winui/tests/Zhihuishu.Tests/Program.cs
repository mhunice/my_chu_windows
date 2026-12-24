using System.Text.Json;
using MyChu_WinUI.Features.Zhihuishu;

var count = 0;
void Check(bool actual, string name)
{
    if (!actual) throw new Exception("FAIL " + name);
    count++;
}
JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

// ---------- crypto ----------
var key = ZhihuishuCrypto.DefaultKey(ZhihuishuCryptoModule.Home);
Check(key.Length == 16, "default home key length");
var cipher = ZhihuishuCrypto.EncryptRaw("{\"status\":3}", key);
Check(cipher != "{\"status\":3}", "encrypt changes payload");
Check(ZhihuishuCrypto.DecryptRaw(cipher, key) == "{\"status\":3}", "aes roundtrip");
var handshake = ZhihuishuCrypto.HandshakeParameter(ZhihuishuCryptoModule.Smart);
Check(Convert.FromBase64String(handshake).Length == 128, "rsa handshake block size");

// ---------- API envelope ----------
Check(ZhihuishuParser.CheckApiResponse(200, "{\"code\":200,\"rt\":{}}").ValueKind == JsonValueKind.Object, "code 200 ok");
Check(ZhihuishuParser.CheckApiResponse(200, "{\"success\":true}").ValueKind == JsonValueKind.Object, "success true ok");
try
{
    ZhihuishuParser.CheckApiResponse(200, "{\"code\":401}");
    Check(false, "401 auth");
}
catch (ZhihuishuException e) { Check(e.Kind == ZhihuishuFailure.Authentication, "401 auth"); }
try
{
    ZhihuishuParser.CheckApiResponse(429, "{}");
    Check(false, "429 rate limit");
}
catch (ZhihuishuException e) { Check(e.Kind == ZhihuishuFailure.RateLimited, "429 rate limit"); }
try
{
    ZhihuishuParser.CheckApiResponse(200, "{\"req\":1}", allowNotFoundAsKeyRefresh: true);
    Check(false, "missing code malformed");
}
catch (ZhihuishuException e) { Check(e.Kind == ZhihuishuFailure.Malformed, "missing code malformed"); }

// ---------- smart courses ----------
var smart = ZhihuishuParser.ParseSmartCourses("""
{"code":200,"rt":[
 {"courseId":11,"classId":22,"courseName":"智慧课A","className":"毛中特","teacherUserName":"周玉琴","schedule":6,"newFlag":true,"startTime":"2026-09-01","endTime":"2027-01-31"},
 {"courseId":"","classId":22,"courseName":"无效"}
]}
""", 3);
Check(smart.Count == 1, "smart courses count");
Check(smart[0].Id == "smart:11:22" && smart[0].Kind == ZhihuishuCourseKind.Smart, "smart course id/kind");
Check(smart[0].TeacherName == "周玉琴" && smart[0].ProgressPercent == 6, "smart course fields");
Check(smart[0].TermOrStatusLabel == "进行中", "smart in-progress label");
Check(smart[0].SupportsTaskLists, "smart task list support");

// ---------- share courses ----------
var share = ZhihuishuParser.ParseShareCourses("""
{"code":200,"result":{"totalCount":1,"courseOpenDtos":[
 {"courseId":33,"recruitId":44,"courseName":"共享课B","teacherName":"杨振斌","progress":0.5,"startTime":"2026-09-01"}
]}}
""", 0);
Check(share.Count == 1 && share[0].Id == "shared:33:44", "share course");
Check(share[0].ProgressPercent == 50, "share progress percent");
Check(share[0].Kind == ZhihuishuCourseKind.Shared, "share kind");

// ---------- smart tasks ----------
var course = new ZhihuishuCourseItem("smart:11:22", "11", "22", "", ZhihuishuCourseKind.Smart,
    "智慧课A", "", "", "进行中", null, null, null, true, null, null);
var tasks = ZhihuishuParser.ParseSmartTasks("""
{"code":200,"data":[
 {"id":101,"taskName":"导论作业","taskType":1,"status":1,"examStatus":1,"startTime":"2026-09-01 08:00","endTime":"2026-10-01 23:59","score":"","totalScore":"10"},
 {"id":102,"taskName":"期末","taskType":2,"status":0,"examStatus":0}
]}
""", course, false, 0);
Check(tasks.Count == 1 && tasks[0].Title == "导论作业", "smart assignments filtered by taskType");
Check(tasks[0].Status == ZhihuishuTaskStatus.Pending && tasks[0].RawStatusLabel == "进行中", "smart task status");
Check(tasks[0].NeedsAction, "smart pending needs action");
Check(tasks[0].SupportsNativeDetail == false, "smart task no native detail");

var exams = ZhihuishuParser.ParseSmartTasks("""
{"code":200,"data":[{"id":102,"taskName":"期末","taskType":2,"status":1,"examStatus":5}]}
""", course, true, 1);
Check(exams.Count == 1 && exams[0].IsExam, "smart exam filtered by taskType");
Check(exams[0].Status == ZhihuishuTaskStatus.Completed, "smart exam completed");

// ---------- share homework ----------
var shareCourse = new ZhihuishuCourseItem("shared:33:44", "33", "", "44", ZhihuishuCourseKind.Shared,
    "共享课B", "", "", "在学", null, null, null, true, null, null);
var page = ZhihuishuParser.ParseShareHomework("""
{"code":200,"rt":{"next":-1,"studentHomeworkList":[
 {"id":201,"examId":301,"examName":"单元测试一","state":1,"meetCourseType":0,"reviewType":0,"endDate":"2026-10-10 23:59","problemNum":5}
]}}
""", shareCourse, false);
Check(page.Items.Count == 1 && page.Items[0].Title == "单元测试一", "share homework title");
Check(page.Items[0].Status == ZhihuishuTaskStatus.Pending && page.Items[0].KindLabel == "单元测试", "share homework status/label");
Check(page.Items[0].EffectiveUri is not null, "share homework detail uri");

// ---------- share exam type ----------
Check(ZhihuishuParser.ParseShareExamType("{\"code\":200,\"rt\":2}") == 2, "share exam type 2");
Check(ZhihuishuParser.ParseShareExamType("{\"code\":200,\"rt\":9}") is null, "share exam type invalid");

// ---------- time parsing ----------
var east8 = ZhihuishuParser.ParseEast8Time(Json("\"2026-09-01 08:00\""));
Check(east8 == new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero), "east8 date time");
var dateOnly = ZhihuishuParser.ParseEast8Time(Json("\"2026-09-01\""));
Check(dateOnly == new DateTimeOffset(2026, 9, 1, 15, 59, 59, TimeSpan.Zero), "date-only gets end of day");
var epoch = ZhihuishuParser.ParseEast8Time(Json("1700000000000"));
Check(epoch == DateTimeOffset.FromUnixTimeMilliseconds(1700000000000), "epoch millis");

// ---------- sanitize URI ----------
var sanitized = ZhihuishuEndpoints.SanitizeCanonicalUri(
    new Uri("https://example.com/x?ticket=a&keep=1&token=b"));
Check(sanitized is not null && !sanitized.ToString().Contains("ticket") &&
      !sanitized.ToString().Contains("token") && sanitized.ToString().Contains("keep=1"), "sanitize sensitive query");
Check(ZhihuishuEndpoints.AllowsDetailUri(new Uri("https://onlineweb.zhihuishu.com/")), "allows zhihuishu detail");
Check(!ZhihuishuEndpoints.AllowsDetailUri(new Uri("https://evil.example.com/")), "rejects other host");

Console.WriteLine($"ZHIHUISHU PARSER: {count} passed");
