using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.Zhihuishu;

public sealed class ZhihuishuNeedsKeyRefreshException : Exception
{
    public ZhihuishuNeedsKeyRefreshException(string detail = "") : base(detail) { }
}

public sealed record ZhihuishuUserCacheInfo(string SchoolId, string RealName);

/// <summary>智慧树响应解析（对照 Flutter <c>zhihuishu_parser.dart</c>）。</summary>
public static class ZhihuishuParser
{
    public const int ShareHomeworkPageSize = 100;
    private const long LegacySmartCutoffMs = 1757433600000L;

    private static readonly Regex DateTimePattern = new(
        @"^(\d{4})-(\d{2})-(\d{2})(?:[ T](\d{2}):(\d{2})(?::(\d{2}))?)?$", RegexOptions.Compiled);

    private static readonly Regex LoginSignaturePattern = new(
        @"passport\.zhihuishu\.com|login\.zhihuishu\.com|ids\.chd\.edu\.cn|authserver/login|统一身份认证|扫码登录",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static JsonElement CheckApiResponse(int statusCode, string body, Uri? location = null,
        bool allowNotFoundAsKeyRefresh = false)
    {
        if (location is not null && LoginSignaturePattern.IsMatch(location.ToString()))
            throw new ZhihuishuException(ZhihuishuFailure.Authentication);
        if (statusCode is 401 or 403) throw new ZhihuishuException(ZhihuishuFailure.Authentication);
        if (statusCode == 429) throw new ZhihuishuException(ZhihuishuFailure.RateLimited);
        if (statusCode == 404 && allowNotFoundAsKeyRefresh)
            throw new ZhihuishuNeedsKeyRefreshException("http_404");
        if (body.Contains("aes解密异常", StringComparison.Ordinal))
            throw new ZhihuishuNeedsKeyRefreshException("aes_decrypt_error");
        if (statusCode < 200 || statusCode >= 300)
        {
            if (LoginSignaturePattern.IsMatch(body))
                throw new ZhihuishuException(ZhihuishuFailure.Authentication);
            throw new ZhihuishuException(ZhihuishuFailure.Unavailable);
        }
        var decoded = DecodeObjectOrNull(body);
        if (decoded is null)
        {
            if (LoginSignaturePattern.IsMatch(body))
                throw new ZhihuishuException(ZhihuishuFailure.Authentication);
            throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        }
        var root = decoded.Value;
        var codeStr = Scalar(root, "code") ?? Scalar(root, "status") ?? Scalar(root, "errorCode") ??
                      Scalar(root, "state");
        var message = StringOf(root, "message");
        if (message.Length == 0) message = StringOf(root, "msg");
        if (codeStr == "401" || codeStr == "403" || message.Contains("未登录") ||
            message.Contains("登录失效") || message.Contains("请登录"))
            throw new ZhihuishuException(ZhihuishuFailure.Authentication);
        var success = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
        var okCode = codeStr is "200" or "0" or "1" || (codeStr is null && success);
        if (!okCode) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        return root;
    }

    public static (string Uuid, string RealName)? ParseCasLogCookie(string rawValue)
    {
        if (rawValue.Length == 0) return null;
        try
        {
            var decodedText = Uri.UnescapeDataString(rawValue);
            var map = DecodeObjectOrNull(decodedText);
            if (map is null) return null;
            var uuid = StringOf(map.Value, "uuid");
            if (uuid.Length == 0) return null;
            return (uuid, StringOf(map.Value, "realName"));
        }
        catch
        {
            return null;
        }
    }

    public static ZhihuishuUserCacheInfo ParseUserCache(string body)
    {
        var map = CheckApiResponse(200, body);
        var rt = Child(map, "rt");
        if (rt is null) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        if (!rt.Value.TryGetProperty("certifyList", out var certifies) ||
            certifies.ValueKind != JsonValueKind.Array || certifies.GetArrayLength() == 0)
            throw new ZhihuishuException(ZhihuishuFailure.UnboundAccount);
        JsonElement? chosen = null;
        foreach (var entry in certifies.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            var sid = IdString(entry, "schoolId");
            if (sid == ZhihuishuEndpoints.DefaultSchoolId) { chosen = entry; break; }
            chosen ??= entry;
        }
        if (chosen is null) throw new ZhihuishuException(ZhihuishuFailure.UnboundAccount);
        var schoolId = IdString(chosen.Value, "schoolId");
        if (schoolId.Length == 0) throw new ZhihuishuException(ZhihuishuFailure.UnboundAccount);
        return new ZhihuishuUserCacheInfo(schoolId, StringOf(rt.Value, "realName"));
    }

    public static string ParseSkipSetPwd(string body)
    {
        var map = CheckApiResponse(200, body);
        var rt = Child(map, "rt");
        var pwd = rt is null ? "" : StringOf(rt.Value, "pwd");
        if (pwd.Length == 0) throw new ZhihuishuException(ZhihuishuFailure.Authentication);
        return pwd;
    }

    public static (string Uuid, string RealName) ParseLoginUserInfo(string body)
    {
        var map = CheckApiResponse(200, body);
        var result = Child(map, "result");
        var uuid = result is null ? "" : StringOf(result.Value, "uuid");
        if (uuid.Length == 0) throw new ZhihuishuException(ZhihuishuFailure.Authentication);
        return (uuid, result is null ? "" : StringOf(result.Value, "realName"));
    }

    public static string ParseHandshakeKeyResponse(string body)
    {
        var map = CheckApiResponse(200, body);
        var rt = Child(map, "rt");
        var sl = rt is null ? "" : StringOf(rt.Value, "sl");
        if (sl.Length == 0) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        return sl;
    }

    // ---------- Courses ----------

    public static List<ZhihuishuCourseItem> ParseSmartCourses(string body, int statusBucket = 3)
    {
        var map = CheckApiResponse(200, body);
        if (!map.TryGetProperty("rt", out var rt) || rt.ValueKind != JsonValueKind.Array)
            throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var courses = new List<ZhihuishuCourseItem>();
        foreach (var raw in rt.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var row = raw;
            var courseId = IdString(row, "courseId");
            var classId = IdString(row, "classId");
            var name = StringOf(row, "courseName").Trim();
            if (courseId.Length == 0 || name.Length == 0) continue;
            var newFlag = row.TryGetProperty("newFlag", out var nf) && nf.ValueKind == JsonValueKind.True;
            var startAt = ParseEast8Time(row.TryGetProperty("startTime", out var st) ? st : default);
            var endAt = ParseEast8Time(row.TryGetProperty("endTime", out var et) ? et : default);
            var isPro = newFlag && (endAt is null || endAt.Value.ToUnixTimeMilliseconds() >= LegacySmartCutoffMs);
            var linkRaw = StringOf(row, "linkUrl");
            Uri? parsedLink = linkRaw.Length > 0 && Uri.TryCreate(linkRaw, UriKind.Absolute, out var l) ? l : null;
            Uri? effectiveLink = parsedLink is not null && ZhihuishuEndpoints.AllowsDetailUri(parsedLink)
                ? parsedLink
                : classId.Length > 0 ? ZhihuishuEndpoints.SmartCourseUri(courseId, classId) : null;
            courses.Add(new ZhihuishuCourseItem(
                $"smart:{courseId}:{classId}", courseId, classId, "", ZhihuishuCourseKind.Smart, name,
                StringOf(row, "className").Trim(), StringOf(row, "teacherUserName").Trim(),
                statusBucket == 3 ? "进行中" : "已完成", IntOrNull(row, "schedule"), startAt, endAt,
                isPro && classId.Length > 0,
                ZhihuishuEndpoints.SanitizeCanonicalUri(effectiveLink), effectiveLink));
        }
        return courses;
    }

    public static List<ZhihuishuCourseItem> ParseShareCourses(string body, int statusBucket = 0)
    {
        var map = CheckApiResponse(200, body);
        var result = Child(map, "result");
        if (result is null) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var totalCount = IntOrNull(result.Value, "totalCount");
        var hasDtos = result.Value.TryGetProperty("courseOpenDtos", out var dtos) &&
                      dtos.ValueKind == JsonValueKind.Array;
        if (totalCount == 0 && !hasDtos) return [];
        if (!hasDtos) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var courses = new List<ZhihuishuCourseItem>();
        foreach (var raw in dtos.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var courseId = IdString(raw, "courseId");
            var recruitId = IdString(raw, "recruitId");
            var name = StringOf(raw, "courseName").Trim();
            if (courseId.Length == 0 || recruitId.Length == 0 || name.Length == 0) continue;
            courses.Add(new ZhihuishuCourseItem(
                $"shared:{courseId}:{recruitId}", courseId, "", recruitId, ZhihuishuCourseKind.Shared, name,
                "", StringOf(raw, "teacherName").Trim(), statusBucket == 1 ? "已完成" : "在学",
                ParseProgressPercent(raw, "progress"),
                ParseEast8Time(raw.TryGetProperty("startTime", out var st) ? st : default),
                ParseEast8Time(raw.TryGetProperty("endTime", out var et) ? et : default),
                true, ZhihuishuEndpoints.OnlineWebHomeUri, ZhihuishuEndpoints.OnlineWebHomeUri));
        }
        return courses;
    }

    public static List<ZhihuishuCourseItem> ParseFlippedCourses(string body)
    {
        var map = CheckApiResponse(200, body);
        var rt = Child(map, "rt");
        if (rt is null || !rt.Value.TryGetProperty("pageList", out var list) ||
            list.ValueKind != JsonValueKind.Array)
            throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var courses = new List<ZhihuishuCourseItem>();
        foreach (var raw in list.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var courseId = IdString(raw, "courseId");
            var name = StringOf(raw, "courseName").Trim();
            if (courseId.Length == 0 || name.Length == 0) continue;
            courses.Add(new ZhihuishuCourseItem(
                $"flipped:{courseId}", courseId, "", "", ZhihuishuCourseKind.Flipped, name,
                StringOf(raw, "className").Trim(), StringOf(raw, "teacherName").Trim(),
                StringOf(raw, "termName").Trim(), null,
                ParseEast8Time(raw.TryGetProperty("startTime", out var st) ? st : default),
                ParseEast8Time(raw.TryGetProperty("endTime", out var et) ? et : default),
                true, ZhihuishuEndpoints.OnlineWebHomeUri, ZhihuishuEndpoints.OnlineWebHomeUri));
        }
        return courses;
    }

    // ---------- Tasks ----------

    public static List<ZhihuishuTaskItem> ParseSmartTasks(string body, ZhihuishuCourseItem course,
        bool isExam, int statusBucket)
    {
        var map = CheckApiResponse(200, body);
        if (!map.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var expectedType = isExam ? 2 : 1;
        var tasks = new List<ZhihuishuTaskItem>();
        foreach (var raw in data.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var taskType = IntOrNull(raw, "taskType");
            if (taskType is not null && taskType != expectedType) continue;
            var id = IdString(raw, "id");
            var title = StringOf(raw, "taskName").Trim();
            if (id.Length == 0 || title.Length == 0) continue;
            var examStatus = IntOrNull(raw, "examStatus");
            var statusInt = IntOrNull(raw, "status");
            var isPeerReview = raw.TryGetProperty("isPeerReview", out var pr) && pr.ValueKind == JsonValueKind.True;
            var submitMode = IntOrNull(raw, "submitMode");
            var status = MapSmartStatus(statusInt, examStatus, statusBucket);
            if (isPeerReview || submitMode == 2) status = ZhihuishuTaskStatus.NeedsCheck;
            var rawLabel = SmartExamStatusLabel(examStatus);
            if (status == ZhihuishuTaskStatus.NeedsCheck && !rawLabel.Contains("互评") &&
                !rawLabel.Contains('组')) rawLabel += " · 待核对";
            var uri = course.ClassId.Length > 0
                ? ZhihuishuEndpoints.SmartTaskUri(course.CourseId, course.ClassId, isExam, id)
                : null;
            tasks.Add(new ZhihuishuTaskItem(
                $"smart:{course.CourseId}:{id}", id, IdString(raw, "examTestId"), course.CourseId,
                course.ClassId, "", ZhihuishuCourseKind.Smart, course.Name, title, isExam, status, rawLabel,
                isExam ? "智慧课程考试" : "智慧课程作业",
                ParseEast8Time(raw.TryGetProperty("startTime", out var st) ? st : default),
                ParseEast8Time(raw.TryGetProperty("endTime", out var et) ? et : default),
                ParseEast8Time(raw.TryGetProperty("latestSubmitTime", out var lt) ? lt : default),
                ParseEast8Time(raw.TryGetProperty("peerReviewEndTime", out var pt) ? pt : default),
                ScoreText(raw, "score"), ScoreText(raw, "totalScore"), "", null, null, null,
                isExam ? ZhihuishuExamMode.Online : ZhihuishuExamMode.None, "", "",
                false, uri, uri));
        }
        return tasks;
    }

    public static List<ZhihuishuTaskItem> ParseSmartExamTodoTasks(string body, ZhihuishuCourseItem course)
    {
        var map = CheckApiResponse(200, body);
        if (!map.TryGetProperty("data", out var data) || data.ValueKind == JsonValueKind.Null) return [];
        if (data.ValueKind != JsonValueKind.Array) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var tasks = new List<ZhihuishuTaskItem>();
        foreach (var raw in data.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) continue;
            var id = FirstId(raw, "id", "taskId", "examId");
            var title = StringOf(raw, "taskName").Trim();
            if (title.Length == 0) title = StringOf(raw, "examName").Trim();
            if (id.Length == 0 || title.Length == 0) continue;
            var uri = course.ClassId.Length > 0
                ? ZhihuishuEndpoints.SmartTaskUri(course.CourseId, course.ClassId, true, id)
                : null;
            var end = raw.TryGetProperty("endTime", out var et) && et.ValueKind != JsonValueKind.Null
                ? et
                : raw.TryGetProperty("endDate", out var ed) ? ed : default;
            tasks.Add(new ZhihuishuTaskItem(
                $"smart:{course.CourseId}:{id}", id, "", course.CourseId, course.ClassId, "",
                ZhihuishuCourseKind.Smart, course.Name, title, true, ZhihuishuTaskStatus.Pending, "待完成",
                "智慧课程考试",
                ParseEast8Time(raw.TryGetProperty("startTime", out var st) ? st : default),
                ParseEast8Time(end), null, null, null, null, "", null, null, null,
                ZhihuishuExamMode.Online, "", "", false, uri, uri));
        }
        return tasks;
    }

    public static ZhihuishuShareHomeworkPage ParseShareHomework(string body, ZhihuishuCourseItem course,
        bool submitted)
    {
        var map = CheckApiResponse(200, body);
        var rt = Child(map, "rt");
        if (rt is null) return new([], false);
        JsonElement? list = null;
        foreach (var key in new[] { "studentHomeworkList", "data", "homeworkList", "list" })
        {
            if (rt.Value.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array)
            {
                list = value;
                break;
            }
        }
        if (list is null) return new([], false);
        var nextVal = IntOrNull(rt.Value, "next");
        var isTruncated = list.Value.GetArrayLength() >= ShareHomeworkPageSize ||
                          (nextVal is not null && nextVal != -1);
        var tasks = new List<ZhihuishuTaskItem>();
        foreach (var raw in list.Value.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var studentTaskId = IdString(raw, "id");
            var examId = IdString(raw, "examId");
            var title = StringOf(raw, "examName").Trim();
            var effectiveId = studentTaskId.Length > 0 ? studentTaskId : examId;
            if (effectiveId.Length == 0 || title.Length == 0) continue;
            var state = IntOrNull(raw, "state");
            var backStatus = IntOrNull(raw, "backStatus");
            var meetType = IntOrNull(raw, "meetCourseType") ?? -1;
            var reviewType = IntOrNull(raw, "reviewType");
            ZhihuishuTaskStatus status;
            string rawLabel;
            if (reviewType == 1) { status = ZhihuishuTaskStatus.NeedsCheck; rawLabel = "互评任务"; }
            else if (!submitted && (backStatus == 1 || state == 5))
            { status = ZhihuishuTaskStatus.Returned; rawLabel = "退回重做"; }
            else if (!submitted && (state == 1 || state == 2))
            { status = ZhihuishuTaskStatus.Pending; rawLabel = state == 2 ? "进行中" : "未提交"; }
            else if (submitted && (state == 3 || state == 4))
            { status = ZhihuishuTaskStatus.Completed; rawLabel = state == 3 ? "待批阅" : "已批阅"; }
            else { status = ZhihuishuTaskStatus.NeedsCheck; rawLabel = "状态待核对"; }
            var kindLabel = meetType switch
            {
                0 => "单元测试",
                1 => "见面课测验",
                _ => "共享课作业",
            };
            var detailUri = reviewType == 1 || status == ZhihuishuTaskStatus.NeedsCheck
                ? null
                : ZhihuishuEndpoints.ShareHomeworkDetailUri(course.CourseId, course.RecruitId,
                    studentTaskId, examId, meetType, submitted);
            var rowCourseName = StringOf(raw, "courseName").Trim();
            tasks.Add(new ZhihuishuTaskItem(
                $"shared:{course.CourseId}:{effectiveId}", effectiveId, examId, course.CourseId, "",
                course.RecruitId, ZhihuishuCourseKind.Shared,
                rowCourseName.Length > 0 ? rowCourseName : course.Name, title, false, status, rawLabel,
                kindLabel,
                ParseEast8Time(raw.TryGetProperty("startTime", out var st) ? st : default),
                ParseEast8Time(raw.TryGetProperty("endDate", out var ed) ? ed : default),
                null, null, ScoreText(raw, "score"), ScoreText(raw, "totalScore"),
                StringOf(raw, "cpOrderNumber").Trim(), IntOrNull(raw, "problemNum"), null, null,
                ZhihuishuExamMode.None, "", "", false, detailUri, detailUri));
        }
        return new(tasks, isTruncated);
    }

    public static int? ParseShareExamType(string body)
    {
        var map = CheckApiResponse(200, body);
        var rt = IntOrNull(map, "rt");
        return rt is >= 1 and <= 3 ? rt : null;
    }

    public static List<ZhihuishuTaskItem> ParseShareExams(string body, ZhihuishuCourseItem course,
        ZhihuishuExamMode mode, bool submitted)
    {
        var map = CheckApiResponse(200, body);
        if (!map.TryGetProperty("rt", out var rt) || rt.ValueKind == JsonValueKind.Null) return [];
        var rows = new List<JsonElement>();
        if (rt.ValueKind == JsonValueKind.Object) rows.Add(rt);
        else if (rt.ValueKind == JsonValueKind.Array) rows.AddRange(rt.EnumerateArray());
        else throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var tasks = new List<ZhihuishuTaskItem>();
        foreach (var raw in rows)
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var id = IdString(raw, "id");
            var examId = IdString(raw, "examId");
            var effectiveId = id.Length > 0 ? id : examId;
            var title = StringOf(raw, "examName").Trim();
            if (effectiveId.Length == 0 || title.Length == 0) continue;
            var state = IntOrNull(raw, "state");
            var arrangeExam = IntOrNull(raw, "arrangeExam");
            ZhihuishuTaskStatus status;
            string rawLabel;
            if (mode == ZhihuishuExamMode.Offline)
            { status = ZhihuishuTaskStatus.NeedsCheck; rawLabel = "线下考试 · 以学校安排为准"; }
            else if (!submitted && (state == 1 || state == 2))
            { status = ZhihuishuTaskStatus.Pending; rawLabel = state == 2 ? "考试中" : "未提交"; }
            else if (!submitted && state == 5)
            { status = ZhihuishuTaskStatus.Returned; rawLabel = "退回重做"; }
            else if (submitted && (state == 3 || state == 4))
            { status = ZhihuishuTaskStatus.Completed; rawLabel = state == 3 ? "已提交，待批阅" : "已批阅"; }
            else { status = ZhihuishuTaskStatus.NeedsCheck; rawLabel = "状态待核对"; }
            var kindLabel = mode switch
            {
                ZhihuishuExamMode.Online => "在线期末考试",
                ZhihuishuExamMode.Room => "机房考试",
                ZhihuishuExamMode.Offline => "线下考试",
                _ => "共享课考试",
            };
            var address = StringOf(raw, "roomAddress").Trim();
            var effectiveAddress = mode == ZhihuishuExamMode.Room && arrangeExam == 1 ? address : "";
            var rowCourseName = StringOf(raw, "courseName").Trim();
            tasks.Add(new ZhihuishuTaskItem(
                $"shared-exam:{course.CourseId}:{effectiveId}", effectiveId, examId, course.CourseId, "",
                course.RecruitId, ZhihuishuCourseKind.Shared,
                rowCourseName.Length > 0 ? rowCourseName : course.Name, title, true, status, rawLabel,
                kindLabel,
                mode == ZhihuishuExamMode.Offline
                    ? null
                    : ParseEast8Time(raw.TryGetProperty("startTime", out var st) ? st : default),
                mode == ZhihuishuExamMode.Offline
                    ? null
                    : ParseEast8Time(raw.TryGetProperty("endDate", out var ed) ? ed : default),
                null, null, ScoreText(raw, "score"), ScoreText(raw, "totalScore"), "",
                IntOrNull(raw, "problemNum"), IntOrNull(raw, "limitTime"),
                IntOrNull(raw, "faStudentExamRemainCount"), mode, effectiveAddress,
                StringOf(raw, "examUserName").Trim(), false,
                ZhihuishuEndpoints.OnlineWebHomeUri, null));
        }
        return tasks;
    }

    public static List<ZhihuishuTaskItem> ParseImportantReminders(string body, bool isExam)
    {
        var map = CheckApiResponse(200, body);
        if (!map.TryGetProperty("rt", out var rt) || rt.ValueKind != JsonValueKind.Array)
            throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var targetType = isExam ? 2 : 1;
        var tasks = new List<ZhihuishuTaskItem>();
        foreach (var raw in rt.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var type = IntOrNull(raw, "type") ?? 1;
            if (type != targetType) continue;
            var hwId = FirstId(raw, "homeworkId", "id");
            var courseId = IdString(raw, "courseId");
            var title = StringOf(raw, "title").Trim();
            if (hwId.Length == 0 || title.Length == 0) continue;
            var isComplete = raw.TryGetProperty("isComplete", out var ic) &&
                             (ic.ValueKind == JsonValueKind.True || IntOrNull(raw, "isComplete") == 1);
            tasks.Add(new ZhihuishuTaskItem(
                $"reminder:{(isExam ? "exam" : "hw")}:{courseId}:{hwId}", hwId, "", courseId, "", "",
                ZhihuishuCourseKind.Flipped, StringOf(raw, "courseName").Trim(), title, isExam,
                isComplete ? ZhihuishuTaskStatus.Completed : ZhihuishuTaskStatus.Pending,
                isComplete ? "已完成" : "待完成", isExam ? "考试提醒" : "作业提醒", null,
                ParseEast8Time(raw.TryGetProperty("endTime", out var et) ? et : default),
                ParseEast8Time(raw.TryGetProperty("submitDate", out var sd) ? sd : default),
                null, ScoreText(raw, "score"), null, "", null, null, null, ZhihuishuExamMode.None, "",
                StringOf(raw, "teacherName").Trim(), !isExam && courseId.Length > 0,
                ZhihuishuEndpoints.OnlineWebHomeUri, ZhihuishuEndpoints.OnlineWebHomeUri));
        }
        return tasks;
    }

    public static List<ZhihuishuTaskItem> ParseNoCommitExams(string body)
    {
        var map = CheckApiResponse(200, body);
        var rt = Child(map, "rt");
        if (rt is null) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        if (!rt.Value.TryGetProperty("data", out var data) || data.ValueKind == JsonValueKind.Null) return [];
        if (data.ValueKind != JsonValueKind.Array) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var tasks = new List<ZhihuishuTaskItem>();
        foreach (var raw in data.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) continue;
            var examId = FirstId(raw, "examId", "id");
            var title = StringOf(raw, "examName").Trim();
            if (title.Length == 0) title = StringOf(raw, "name").Trim();
            if (examId.Length == 0 || title.Length == 0) continue;
            var courseId = IdString(raw, "courseId");
            JsonElement end = raw.TryGetProperty("endTime", out var et) && et.ValueKind != JsonValueKind.Null
                ? et
                : raw.TryGetProperty("endDate", out var ed) && ed.ValueKind != JsonValueKind.Null
                    ? ed
                    : raw.TryGetProperty("examEndTime", out var ee) ? ee : default;
            tasks.Add(new ZhihuishuTaskItem(
                $"nocommit:{courseId}:{examId}", examId, examId, courseId, "", "",
                ZhihuishuCourseKind.Shared, StringOf(raw, "courseName").Trim(), title, true,
                ZhihuishuTaskStatus.Pending, "未提交", "未提交考试", null, ParseEast8Time(end),
                null, null, null, null, "", null, null, null, ZhihuishuExamMode.Online, "", "", false,
                ZhihuishuEndpoints.OnlineWebHomeUri, null));
        }
        return tasks;
    }

    public static List<ZhihuishuTaskItem> ParseFlippedTasks(string body, ZhihuishuCourseItem course,
        bool isExam)
    {
        var map = CheckApiResponse(200, body);
        if (!map.TryGetProperty("rt", out var rt) || rt.ValueKind != JsonValueKind.Array)
            throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var tasks = new List<ZhihuishuTaskItem>();
        foreach (var raw in rt.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
            var id = FirstId(raw, "homeworkId", "examId", "id");
            var title = StringOf(raw, "title").Trim();
            if (title.Length == 0) title = StringOf(raw, "name").Trim();
            if (id.Length == 0 || title.Length == 0) continue;
            var isComplete = raw.TryGetProperty("isComplete", out var ic) && ic.ValueKind == JsonValueKind.True ||
                             IntOrNull(raw, "isComplete") == 1 || IntOrNull(raw, "status") == 1 ||
                             IntOrNull(raw, "status") == 2;
            var due = raw.TryGetProperty("endTime", out var et) && et.ValueKind != JsonValueKind.Null
                ? et
                : raw.TryGetProperty("endDate", out var ed) ? ed : default;
            tasks.Add(new ZhihuishuTaskItem(
                $"flipped:{(isExam ? "exam" : "hw")}:{course.CourseId}:{id}", id, "", course.CourseId, "",
                "", ZhihuishuCourseKind.Flipped, course.Name, title, isExam,
                isComplete ? ZhihuishuTaskStatus.Completed : ZhihuishuTaskStatus.Pending,
                isComplete ? "已完成" : "待完成", isExam ? "翻转课考试" : "翻转课作业",
                ParseEast8Time(raw.TryGetProperty("startTime", out var st) ? st : default),
                ParseEast8Time(due), null, null,
                ScoreText(raw, "score") ?? ScoreText(raw, "homeworkScore"), null, "", null, null, null,
                ZhihuishuExamMode.None, "", "", !isExam, ZhihuishuEndpoints.OnlineWebHomeUri,
                ZhihuishuEndpoints.OnlineWebHomeUri));
        }
        return tasks;
    }

    // ---------- Homework detail ----------

    public static ZhihuishuHomeworkDetail ParseHomeworkDetail(
        string infoBody, string? dirBody, string? paperBody, string homeworkId, string courseId,
        string fallbackCourseName = "", string fallbackTitle = "")
    {
        var infoMap = CheckApiResponse(200, infoBody);
        var rt = Child(infoMap, "rt");
        if (rt is null) throw new ZhihuishuException(ZhihuishuFailure.Malformed);
        var contentHtml = StringOf(rt.Value, "content");
        var teacherFiles = ParseAttachments(rt.Value, "homeworkFileList", false);
        var studentFiles = ParseAttachments(rt.Value, "userAnswerFileList", true);
        if (!string.IsNullOrEmpty(dirBody))
        {
            try
            {
                var dirMap = CheckApiResponse(200, dirBody);
                var dirRt = Child(dirMap, "rt");
                if (dirRt is not null)
                {
                    var dirContent = StringOf(dirRt.Value, "content");
                    if (dirContent.Length > contentHtml.Length) contentHtml = dirContent;
                    var dirFiles = ParseAttachments(dirRt.Value, "fileList", false);
                    if (dirFiles.Count > 0) teacherFiles = dirFiles;
                }
            }
            catch (ZhihuishuException)
            {
            }
        }
        var paperId = IdString(rt.Value, "paperId");
        var isPaper = paperId.Length > 0 && paperId != "0";
        var questions = new List<ZhihuishuQuestionSummary>();
        if (isPaper && !string.IsNullOrEmpty(paperBody))
        {
            var paperMap = CheckApiResponse(200, paperBody);
            var paperRt = Child(paperMap, "rt");
            if (paperRt is not null && paperRt.Value.TryGetProperty("groupDtoList", out var groups) &&
                groups.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in groups.EnumerateArray())
                {
                    if (group.ValueKind != JsonValueKind.Object) continue;
                    var groupTitle = StringOf(group, "groupName").Trim();
                    if (groupTitle.Length == 0) groupTitle = StringOf(group, "title").Trim();
                    if (!group.TryGetProperty("questionDtoList", out var qList) ||
                        qList.ValueKind != JsonValueKind.Array) continue;
                    foreach (var q in qList.EnumerateArray())
                    {
                        if (q.ValueKind != JsonValueKind.Object) continue;
                        var stemHtml = StringOf(q, "name");
                        if (stemHtml.Length == 0) stemHtml = StringOf(q, "content");
                        var stem = HtmlToReadableText(stemHtml).Text;
                        if (stem.Length == 0) continue;
                        questions.Add(new ZhihuishuQuestionSummary(groupTitle,
                            StringOf(q, "questionTypeName").Trim(), stem, ScoreText(q, "score")));
                    }
                }
            }
        }
        var cleaned = HtmlToReadableText(contentHtml);
        var title = StringOf(rt.Value, "title").Trim();
        if (title.Length == 0) title = fallbackTitle;
        var courseName = StringOf(rt.Value, "courseName").Trim();
        if (courseName.Length == 0) courseName = fallbackCourseName;
        var statusNum = IntOrNull(rt.Value, "status");
        var submitted = studentFiles.Count > 0 || statusNum is 1 or 2 or 3 or 4;
        return new ZhihuishuHomeworkDetail(homeworkId, courseId, title, courseName, cleaned.Text,
            cleaned.Links, ParseEast8Time(rt.Value.TryGetProperty("endTime", out var et) ? et : default),
            ScoreText(rt.Value, "homeworkScore"), submitted, isPaper, teacherFiles, studentFiles,
            questions);
    }

    public static (string Text, List<ZhihuishuHomeworkLink> Links) HtmlToReadableText(string htmlContent)
    {
        if (string.IsNullOrWhiteSpace(htmlContent)) return ("", []);
        var value = Regex.Replace(htmlContent, "(?is)<(script|style)\\b[^>]*>.*?</\\1>", string.Empty);
        value = Regex.Replace(value, "(?is)<br\\s*/?>", "\n");
        value = Regex.Replace(value, "(?is)</(p|div|li|tr|h[1-6])\\s*>", "\n");
        value = Regex.Replace(value, "(?is)<a\\b[^>]*href\\s*=\\s*[\"']([^\"']*)[\"'][^>]*>(.*?)</a>", match =>
        {
            var href = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
            var label = TextOf(match.Groups[2].Value);
            return label.Length > 0 && label != href ? label + "（" + href + "）" : (label.Length > 0 ? label : href);
        });
        var text = TextOf(value);
        var lines = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = Regex.Replace(rawLine, "[ \t]+", " ").Trim();
            if (line.Length == 0)
            {
                if (lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
            }
            else lines.Add(line);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var links = new List<ZhihuishuHomeworkLink>();
        foreach (Match match in Regex.Matches(htmlContent,
                     "(?is)<a\\b[^>]*href\\s*=\\s*[\"']([^\"']*)[\"'][^>]*>(.*?)</a>"))
        {
            var href = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
            if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) continue;
            if ((uri.Scheme != "http" && uri.Scheme != "https") || uri.Host.Length == 0) continue;
            var label = TextOf(match.Groups[2].Value);
            if (links.Any(l => l.Uri == uri)) continue;
            links.Add(new ZhihuishuHomeworkLink(label.Length > 0 ? label : href, uri));
        }
        return (string.Join('\n', lines), links);
    }

    public static DateTimeOffset? ParseEast8Time(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Undefined || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number)
        {
            return EpochToUtc((long)value.GetDouble());
        }
        var text = value.ValueKind == JsonValueKind.String ? (value.GetString() ?? "").Trim() : value.ToString().Trim();
        if (text.Length == 0) return null;
        if (Regex.IsMatch(text, "^\\d+$"))
        {
            if (!long.TryParse(text, out var digits)) return null;
            return EpochToUtc(digits);
        }
        var match = DateTimePattern.Match(text);
        if (match.Success)
        {
            var year = int.Parse(match.Groups[1].Value);
            var month = int.Parse(match.Groups[2].Value);
            var day = int.Parse(match.Groups[3].Value);
            var hasTime = match.Groups[4].Success;
            var hour = hasTime ? int.Parse(match.Groups[4].Value) : 23;
            var minute = hasTime ? int.Parse(match.Groups[5].Value) : 59;
            var second = match.Groups[6].Success ? int.Parse(match.Groups[6].Value) : (hasTime ? 0 : 59);
            if (year < 2000 || year > 2100 || month < 1 || month > 12 || day < 1 || day > 31 ||
                hour > 23 || minute > 59 || second > 59) return null;
            try
            {
                var wall = new DateTime(year, month, day, hour, minute, second);
                if (wall.Year != year || wall.Month != month || wall.Day != day ||
                    wall.Hour != hour || wall.Minute != minute || wall.Second != second) return null;
                return new DateTimeOffset(wall, TimeSpan.FromHours(8)).ToUniversalTime();
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToUniversalTime() : null;
    }

    private static DateTimeOffset? EpochToUtc(long raw)
    {
        if (raw <= 0) return null;
        var ms = raw > 100000000000 ? raw : raw * 1000;
        try
        {
            var dt = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToUniversalTime();
            return dt.Year is >= 2000 and <= 2100 ? dt : null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string SmartExamStatusLabel(int? examStatus) => examStatus switch
    {
        0 => "未开始",
        1 => "进行中",
        5 => "已完成",
        6 => "已批阅",
        7 => "逾期未提交",
        8 => "可补交",
        10 => "退回重做",
        11 => "未组队",
        12 => "仅组长提交",
        13 => "互评",
        14 => "未通关",
        15 => "去组队",
        _ => "状态待核对",
    };

    private static ZhihuishuTaskStatus MapSmartStatus(int? statusInt, int? examStatus, int bucket)
    {
        if (statusInt is null or < 0 or > 2) return ZhihuishuTaskStatus.NeedsCheck;
        if (statusInt == 0 && examStatus != 0) return ZhihuishuTaskStatus.NeedsCheck;
        if ((statusInt == 0 || statusInt == 1) && examStatus == 7) return ZhihuishuTaskStatus.NeedsCheck;
        if (bucket == 0)
        {
            return examStatus switch
            {
                0 or 1 or 7 or 8 => ZhihuishuTaskStatus.Pending,
                10 => ZhihuishuTaskStatus.Returned,
                _ => ZhihuishuTaskStatus.NeedsCheck,
            };
        }
        if (bucket == 1)
        {
            return examStatus is 5 or 6 ? ZhihuishuTaskStatus.Completed : ZhihuishuTaskStatus.NeedsCheck;
        }
        return ZhihuishuTaskStatus.NeedsCheck;
    }

    private static List<ZhihuishuHomeworkAttachment> ParseAttachments(JsonElement rt, string key,
        bool isStudentSubmission)
    {
        if (!rt.TryGetProperty(key, out var rawList) || rawList.ValueKind != JsonValueKind.Array) return [];
        var result = new List<ZhihuishuHomeworkAttachment>();
        foreach (var raw in rawList.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) continue;
            var rawUrl = StringOf(raw, "fileUrl").Trim();
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)) continue;
            if (uri.Scheme != "https" && uri.Scheme != "http") continue;
            var httpsUri = uri.Scheme == "http" && uri.Host.ToLowerInvariant().EndsWith(".zhihuishu.com")
                ? new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri
                : uri;
            var title = StringOf(raw, "fileTitle").Trim();
            if (title.Length == 0) title = StringOf(raw, "fileName").Trim();
            var fileType = StringOf(raw, "suffixTypeName").Trim();
            if (fileType.Length == 0) fileType = StringOf(raw, "fileType").Trim();
            result.Add(new ZhihuishuHomeworkAttachment(title.Length > 0 ? title : "附件", httpsUri,
                fileType, IntOrNull(raw, "fileSize"), isStudentSubmission));
        }
        return result;
    }

    // ---------- Helpers ----------

    private static JsonElement? DecodeObjectOrNull(string body)
    {
        try
        {
            var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                return null;
            }
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Child(JsonElement parent, string key)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(key, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Null) return null;
        return value;
    }

    private static string StringOf(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value))
            return "";
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    }

    private static string? Scalar(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    private static string IdString(JsonElement element, string key)
    {
        var value = element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var v) ? v : default;
        return IdValue(value);
    }

    private static string FirstId(JsonElement element, params string[] keys)
    {
        foreach (var key in keys)
        {
            var id = IdString(element, key);
            if (id.Length > 0) return id;
        }
        return "";
    }

    private static string IdValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => (value.GetString() ?? "").Trim(),
        JsonValueKind.Number => value.GetRawText(),
        _ => "",
    };

    private static int? IntOrNull(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value))
            return null;
        return IntValue(value);
    }

    private static int? IntValue(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt32(out var i)) return i;
            return (int)value.GetDouble();
        }
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = (value.GetString() ?? "").Trim();
            if (text.Length == 0) return null;
            if (int.TryParse(text, out var i)) return i;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                return (int)d;
        }
        return null;
    }

    private static int? ParseProgressPercent(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value))
            return null;
        double? num = value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String => double.TryParse(value.GetString(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var d) ? d : null,
            _ => null,
        };
        if (num is null || double.IsNaN(num.Value) || double.IsInfinity(num.Value)) return null;
        if (num > 0 && num <= 1) return (int)Math.Round(num.Value * 100);
        return Math.Clamp((int)Math.Round(num.Value), 0, 100);
    }

    private static string? ScoreText(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Null) return null;
        var text = value.ValueKind == JsonValueKind.String ? (value.GetString() ?? "").Trim()
            : value.ToString().Trim();
        return text.Length == 0 ? null : text;
    }

    private static string TextOf(string html) =>
        WebUtility.HtmlDecode(Regex.Replace(html ?? string.Empty, "(?is)<[^>]+>", string.Empty));
}
