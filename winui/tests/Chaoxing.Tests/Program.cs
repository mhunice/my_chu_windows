using MyChu_WinUI.Features.Chaoxing;

var count = 0;
void Check(bool actual, string name)
{
    if (!actual) throw new Exception("FAIL " + name);
    count++;
}

// ---- checkResponse ----
try { ChaoxingParser.CheckResponse(200, "<html>ok</html>"); Check(true, "200 passes"); }
catch { Check(false, "200 passes"); }
try { ChaoxingParser.CheckResponse(202, "x"); Check(false, "202 verification"); }
catch (ChaoxingException e) { Check(e.Kind == ChaoxingFailure.Verification, "202 verification"); }
try { ChaoxingParser.CheckResponse(200, "<html>安全验证</html>"); Check(false, "verify text"); }
catch (ChaoxingException e) { Check(e.Kind == ChaoxingFailure.Verification, "verify text"); }
try { ChaoxingParser.CheckResponse(200, "<html id=\"loginform\"></html>"); Check(false, "login page"); }
catch (ChaoxingException e) { Check(e.Kind == ChaoxingFailure.Authentication, "login page"); }
try { ChaoxingParser.CheckResponse(500, "boom"); Check(false, "500 unavailable"); }
catch (ChaoxingException e) { Check(e.Kind == ChaoxingFailure.Unavailable, "500 unavailable"); }

// ---- courses ----
const string coursesJson = """
{"result":1,"channelList":[
 {"key":"999","content":{"id":"456","cpi":"789","course":{"data":[{"id":"111","name":"高等数学A","teacherfactor":"张三"}]}}},
 {"key":"998","content":{"id":"457","course":{"data":[]}}},
 {"key":"997","content":{"id":"458","clazzId":"459","course":[{"id":"112","name":"大学物理"}]}}
]}
""";
var courses = ChaoxingParser.ParseCourses(coursesJson);
Check(courses.Count == 2, "courses skips empty folder");
Check(courses[0].Title == "高等数学A" && courses[0].CourseName == "张三", "course fields");
Check(courses[0].Id == "111:456", "course id");
Check(courses[0].CanonicalUri!.ToString().Contains("courseId=111") &&
      courses[0].CanonicalUri!.ToString().Contains("clazzid=456") &&
      courses[0].CanonicalUri!.ToString().Contains("cpi=789"), "course uri");
Check(courses[1].Id == "112:458", "course clazzId fallback");
try { ChaoxingParser.ParseCourses("{\"result\":0,\"channelList\":[]}"); Check(false, "result 0 auth"); }
catch (ChaoxingException e) { Check(e.Kind == ChaoxingFailure.Authentication, "result 0 auth"); }

// ---- assignment tasks ----
const string assignmentsHtml = """
<html><body><ul>
<li onclick="goTask(1)" data="https://mooc1.chaoxing.com/mooc-ans/work/dowork?workId=123&courseId=456&clazzId=789" data-endtime="2026-12-30 23:59:00">
  <div role="option"><p>第一次作业</p></div>
  <span class="status">未提交</span>
  <span>《高等数学A》 截止时间：2026-12-30 23:59 剩余 2天 3小时</span>
</li>
</ul></body></html>
""";
var assignments = ChaoxingParser.ParseTasks(assignmentsHtml, exams: false,
    now: new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
Check(assignments.Count == 1, "assignment count");
Check(assignments[0].Title == "第一次作业", "assignment title");
Check(assignments[0].CourseName == "高等数学A", "assignment course");
Check(assignments[0].Status == ChaoxingTaskStatus.Pending, "assignment status");
Check(assignments[0].StatusText == "未提交", "assignment status text");
Check(assignments[0].Id == "456:789:123", "assignment id");
Check(assignments[0].TimeQuality == ChaoxingTimeQuality.Exact &&
      assignments[0].At == DateTimeOffset.Parse("2026-12-30 15:59:00Z").ToUniversalTime(),
    "assignment exact time from data-endtime");
Check(assignments[0].CanonicalUri!.ToString().Contains("taskrefId=123"), "assignment canonical");

const string assignmentsRemaining = """
<html><body><ul>
<li onclick="goTask(2)" data="https://mooc1.chaoxing.com/mooc-ans/work/dowork?workId=55&courseId=1&clazzId=2">
  <div role="option"><p>无截止时间作业</p></div>
  <span class="status">已批阅</span>
  <span>《课程》 剩余 1天 2小时 30分钟</span>
</li>
</ul></body></html>
""";
var remaining = ChaoxingParser.ParseTasks(assignmentsRemaining, exams: false,
    now: new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
Check(remaining[0].TimeQuality == ChaoxingTimeQuality.Estimated, "remaining estimated");
Check(remaining[0].At == new DateTimeOffset(2026, 12, 21, 2, 30, 0, TimeSpan.Zero), "remaining value");
Check(remaining[0].Status == ChaoxingTaskStatus.Graded, "graded status");

const string emptyAssignments = "<html><body><div>暂无作业</div></body></html>";
Check(ChaoxingParser.ParseTasks(emptyAssignments, exams: false, now: DateTimeOffset.UtcNow).Count == 0,
    "confirmed empty assignments");
try
{
    ChaoxingParser.ParseTasks("<html><body><div>nothing</div></body></html>", exams: false,
        now: DateTimeOffset.UtcNow);
    Check(false, "unknown page invalid");
}
catch (ChaoxingException e) { Check(e.Kind == ChaoxingFailure.InvalidResponse, "unknown page invalid"); }

// ---- exam tasks ----
const string examsHtml = """
<html><body><ul class="ks_list">
<li title="期末考试" data="https://mooc1.chaoxing.com/exam-ans/exam/test/examcode?examId=77&courseId=456&classId=789" class="ks_item">
  <span class="ks_state">未开始</span><span>《高等数学A》 考试时间：2027-01-10 08:30</span>
</li>
</ul></body></html>
""";
var exams = ChaoxingParser.ParseTasks(examsHtml, exams: true, now: DateTimeOffset.UtcNow);
Check(exams.Count == 1, "exam count");
Check(exams[0].Title == "期末考试", "exam title attr");
Check(exams[0].Status == ChaoxingTaskStatus.NotOpen, "exam not open");
Check(exams[0].Id == "456:789:77", "exam id");
Check(exams[0].At == new DateTimeOffset(2027, 1, 10, 0, 30, 0, TimeSpan.Zero), "exam time");
Check(exams[0].EffectiveUri!.ToString().StartsWith("https://mooc1.chaoxing.com/"), "exam launch uri");

// ---- task status mapping ----
Check(ChaoxingParser.TaskStatus("进行中") == ChaoxingTaskStatus.Pending, "status 进行中");
Check(ChaoxingParser.TaskStatus("暂时无法开始", notOpen: true) == ChaoxingTaskStatus.NotOpen, "status notOpen flag");
Check(ChaoxingParser.TaskStatus("已退回") == ChaoxingTaskStatus.Returned, "status 退回");
Check(ChaoxingParser.TaskStatus("已提交") == ChaoxingTaskStatus.Submitted, "status 已提交");
Check(ChaoxingParser.TaskStatus("已批阅") == ChaoxingTaskStatus.Graded, "status 已批阅");
Check(ChaoxingParser.TaskStatus("已截止") == ChaoxingTaskStatus.Closed, "status 已截止");
Check(ChaoxingParser.TaskStatus("") == ChaoxingTaskStatus.Unknown, "status unknown");

// ---- timestamps ----
Check(ChaoxingParser.ParseTimestamp("2026-12-20 10:00:00") ==
      new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero), "east8 interpretation");
Check(ChaoxingParser.ParseTimestamp("2026-12-20 10:00:00+09:00") ==
      new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero), "explicit offset");
Check(ChaoxingParser.ParseTimestamp("1700000000") ==
      DateTimeOffset.FromUnixTimeSeconds(1700000000), "epoch seconds");
Check(ChaoxingParser.ParseTimestamp("1700000000000") ==
      DateTimeOffset.FromUnixTimeMilliseconds(1700000000000), "epoch millis");
Check(ChaoxingParser.ParseTimestamp("2026-13-40 25:00:00") is null, "invalid date rejected");
Check(ChaoxingParser.ParseTimestamp("not a date") is null, "garbage rejected");

// ---- notices ----
const string noticesJson = """
{"notices":{"list":[
 {"uuid":"fid$abc123","title":"关于期末考试的通知","createrName":"教务处","sendTime":"2026-12-20 10:00:00","isread":"0"},
 {"uuid":"fid$def456","content":"正文摘要第一行\n第二行","senderName":"学院","insertTime":"2026-12-19 09:00:00","isread":"1"}
],"lastGetId":"cursor1"}}
""";
var notices = ChaoxingParser.ParseNotices(noticesJson, DateTimeOffset.UtcNow);
Check(notices.Items.Count == 2, "notices count");
Check(notices.Items[0].Unread && !notices.Items[1].Unread, "notice unread");
Check(notices.Items[0].CourseName == "教务处", "notice sender");
Check(notices.Items[1].Title == "正文摘要第一行", "notice content title fallback");
Check(notices.Cursor == "cursor1", "notice cursor");
var noticesAgain = ChaoxingParser.ParseNotices(noticesJson, DateTimeOffset.UtcNow, previousCursor: "cursor1");
Check(noticesAgain.Cursor is null, "cursor stops on repeat");
try { ChaoxingParser.ParseNotices("{\"notices\":{}}", DateTimeOffset.UtcNow); Check(false, "notices invalid"); }
catch (ChaoxingException e) { Check(e.Kind == ChaoxingFailure.InvalidResponse, "notices invalid"); }

// ---- notice detail ----
const string detailJson = """
{"status":true,"msg":{"content":"<style>.x{}</style><p>第一段<br>换行</p><p>第二段</p><script>bad()</script>","attachment":"[{\"url\":\"https://notice.chaoxing.com/files/a.pdf\",\"name\":\"附件A\"},{\"downloadUrl\":\"https://outside.example.com/x\",\"title\":\"外部\"}]"}}
""";
var detail = ChaoxingParser.ParseNoticeDetail(detailJson);
Check(detail.Text.Contains("第一段") && detail.Text.Contains("换行") && detail.Text.Contains("第二段"), "detail text");
Check(!detail.Text.Contains("bad()") && !detail.Text.Contains(".x{}"), "detail strips scripts/styles");
Check(detail.Attachments.Count == 1 && detail.Attachments[0].Name == "附件A", "detail attachments filtered");

// ---- profile ----
Check(ChaoxingParser.ProfileName("<html><p class=\"userName\"> 张三 </p></html>") == "张三", "profile name");
Check(ChaoxingParser.ProfileName("<html><span class=\"personalName\">李四</span></html>") == "李四", "profile personal");
Check(ChaoxingParser.ProfileName("<html></html>") is null, "profile none");

// ---- 2026 assignment list markup: eval row skipped, status span without class ----
const string newAssignmentsHtml = """
<html><body><ul class="nav">
<li onclick="goTask(this);" data="https://mooc1-api.chaoxing.com/mooc-ans/work/phone/eval-list?courseId=1&classId=2&workRelationId=9&enc=abc">
  <div role="option"><p aria-hidden="true">第四章作业</p><span aria-hidden="true">已互评 </span><span aria-hidden="true">《线性代数》</span></div>
</li>
<li onclick="goTask(this);" data="https://mooc1-api.chaoxing.com/mooc-ans/android/mtaskmsgspecial?taskrefId=57812517&courseId=266088465&clazzId=151941858&type=work">
  <div role="option"><p aria-hidden="true">第五章作业</p><span aria-hidden="true">待批阅</span><span aria-hidden="true">《线性代数课程...》</span></div>
</li>
</ul></body></html>
""";
var newAssignments = ChaoxingParser.ParseTasks(newAssignmentsHtml, exams: false, now: DateTimeOffset.UtcNow);
Check(newAssignments.Count == 1, "2026 markup skips eval row");
Check(newAssignments[0].Title == "第五章作业", "2026 markup title");
Check(newAssignments[0].Status == ChaoxingTaskStatus.Submitted, "2026 markup status");
Check(newAssignments[0].CourseName == "线性代数课程...", "2026 markup course");

Console.WriteLine($"CHAOXING PARSER: {count} passed");
