namespace MyChu_WinUI.Features.Zhihuishu;

/// <summary>智慧树平台稳定标识、API 端点与受限域名策略（对照 Flutter ZhihuishuEndpoints）。</summary>
public static class ZhihuishuEndpoints
{
    public const string FeatureId = "feature.zhihuishu";
    public const string DefaultSchoolId = "1165";
    public const string OnlineWebReferer = "https://onlineweb.zhihuishu.com/";
    public const string AiWebReferer = "https://ai-smart-course-student-pro.zhihuishu.com/";
    public const string AiWebOrigin = "https://ai-smart-course-student-pro.zhihuishu.com";
    public const string ExamWebReferer = "https://onlineexamh5new.zhihuishu.com/stuExamWeb.html";
    public const string ShareStudyReferer = "https://studyh5.zhihuishu.com/";
    public const string FlipExamDocumentReferer = "https://hiexam.zhihuishu.com/atHomeworkExam/";

    private const string OnlineGoLogin =
        "https://onlineservice-api.zhihuishu.com/gateway/f/v1/login/gologin";

    private static readonly string PolymasSsoTarget =
        "https://cloudapi.polymas.com/oauth/login/ssoLogin?redirect=" + Uri.EscapeDataString(OnlineGoLogin);

    public static readonly Uri CasAuthorizeUri = new(
        "https://zhsoc.zhihuishu.com/api/authorize?source=chd&targetUrl=" +
        Uri.EscapeDataString(PolymasSsoTarget));

    public static readonly Uri UserCacheUriBase = new("https://user.zhihuishu.com/zhsuser/user/cache/");
    public static readonly Uri SkipSetUriBase = new("https://user.zhihuishu.com/zhsuser/login/code/skipSet/");
    public static readonly Uri SelectSchoolUriBase = new("https://user.zhihuishu.com/zhsuser/login/selectSchool/");
    public static readonly Uri OnlineServiceGoLoginUri = new(OnlineGoLogin);
    public static readonly Uri LoginUserInfoUriBase =
        new("https://onlineservice-api.zhihuishu.com/gateway/f/v1/login/getLoginUserInfo");
    public static readonly Uri KeyHandshakeUriBase =
        new("https://appcomm-user.zhihuishu.com/app-commserv-user/c/has");

    public static readonly Uri SmartCourseListUri =
        new("https://onlineservice-api.zhihuishu.com/gateway/t/v1/student/queryStudentAICourseList");
    public static readonly Uri ShareCourseListUri =
        new("https://onlineservice-api.zhihuishu.com/gateway/t/v1/student/course/share/queryShareCourseInfo");
    public static readonly Uri FlippedCourseListUri =
        new("https://hike-teaching-api.zhihuishu.com/gateway/t/v1/student/online/course/getCourseList");
    public static readonly Uri SmartTaskListApiUri =
        new("https://kg-run-student.zhihuishu.com/student/gateway/t/task/taskList");
    public static readonly Uri SmartExamTodoTasksUri =
        new("https://kg-ai-run.zhihuishu.com/run/gateway/t/stu/task/v2/get-exam-todo-tasks");
    public static readonly Uri ShareHomeworkUri =
        new("https://studentexam-api.zhihuishu.com/studentExam/gateway/t/v1/student/getStudentHomework");
    public static readonly Uri ShareExamTypeUri =
        new("https://taurusexam-api.zhihuishu.com/taurusExam/gateway/t/v1/exam/getExamType");
    public static readonly Uri ShareFinalExamUri =
        new("https://taurusexam-api.zhihuishu.com/taurusExam/gateway/t/v1/student/getStudentFinalExam");
    public static readonly Uri ShareRoomExamUri =
        new("https://taurusexam-api.zhihuishu.com/taurusExam/gateway/t/v1/student/getStudentRoomExam");
    public static readonly Uri ShareOfflineExamUri =
        new("https://taurusexam-api.zhihuishu.com/taurusExam/gateway/t/v1/student/getStudentOfflineExam");
    public static readonly Uri NoCommitExamUri =
        new("https://onlineservice-api.zhihuishu.com/gateway/t/v1/student/getStudentNoCommitExam");
    public static readonly Uri ImportantReminderListUri =
        new("https://hike-examstu.zhihuishu.com/zhsathome/homework/findImportantReminderList");
    public static readonly Uri FlippedHomeworkListUri =
        new("https://hiexam-server.zhihuishu.com/zhsathome/homeworkUser/List");
    public static readonly Uri FlippedExamListUri =
        new("https://hike-examstu.zhihuishu.com/zhsathome/examStu/List");
    public static readonly Uri HomeworkDetailInfoUri =
        new("https://hiexam-server.zhihuishu.com/zhsathome/homeworkUserDir/Info");
    public static readonly Uri HomeworkDetailDirUri =
        new("https://hiexam-server.zhihuishu.com/zhsathome/homeworkDir/homeworkDirGet2");
    public static readonly Uri HomeworkDetailPaperUri =
        new("https://hiexam-server.zhihuishu.com/zhsathome/homeworkUserPaper/getDetailList");

    public static readonly Uri OnlineWebHomeUri = new("https://onlineweb.zhihuishu.com/");

    public static Uri UserCacheUri(string cacheId) => new(
        "https://user.zhihuishu.com/zhsuser/user/cache/" + Uri.EscapeDataString(cacheId));
    public static Uri SkipSetUri(string cacheId) => new(
        "https://user.zhihuishu.com/zhsuser/login/code/skipSet/" + Uri.EscapeDataString(cacheId));
    public static Uri SelectSchoolUri(string cacheId, string schoolId) => new(
        "https://user.zhihuishu.com/zhsuser/login/selectSchool/" + Uri.EscapeDataString(cacheId) +
        "?schoolId=" + Uri.EscapeDataString(schoolId));
    public static Uri PassportLoginUri(string pwd, Uri service) => new(
        "https://passport.zhihuishu.com/login?pwd=" + Uri.EscapeDataString(pwd) +
        "&service=" + Uri.EscapeDataString(service.ToString()));
    public static Uri PassportCasLoginUri(Uri service) => new(
        "https://passport.zhihuishu.com/cas/login?service=" + Uri.EscapeDataString(service.ToString()));
    public static Uri LoginUserInfoUri(long ms) => new(
        "https://onlineservice-api.zhihuishu.com/gateway/f/v1/login/getLoginUserInfo?time=" + ms);
    public static Uri KeyHandshakeUri(string encryptedUid) => new(
        "https://appcomm-user.zhihuishu.com/app-commserv-user/c/has?uid=" + Uri.EscapeDataString(encryptedUid));

    public static Uri SmartCourseUri(string courseId, string classId) => new(
        $"https://ai-smart-course-student-pro.zhihuishu.com/singleCourse/knowledgeStudy/{Uri.EscapeDataString(courseId)}/{Uri.EscapeDataString(classId)}");

    public static Uri SmartTaskUri(string courseId, string classId, bool isExam, string taskId) => new(
        $"https://ai-smart-course-student-pro.zhihuishu.com/singleCourse/taskAndExam/{Uri.EscapeDataString(courseId)}/{Uri.EscapeDataString(classId)}" +
        $"?taskType={(isExam ? "2" : "1")}&taskId={Uri.EscapeDataString(taskId)}");

    public static Uri? ShareHomeworkDetailUri(
        string courseId, string recruitId, string studentTaskId, string examId,
        int meetCourseType, bool submitted)
    {
        if (meetCourseType != 0 && meetCourseType != 1) return null;
        if (submitted)
        {
            return new Uri(
                "https://onlineexamh5new.zhihuishu.com/stuExamWeb.html#/webExamList/doHomework/" +
                $"{Uri.EscapeDataString(courseId)}/{Uri.EscapeDataString(recruitId)}" +
                $"?id={Uri.EscapeDataString(studentTaskId)}&examId={Uri.EscapeDataString(examId)}&type=2");
        }
        return new Uri(
            "https://onlineexamh5new.zhihuishu.com/stuExamWeb.html#/webExamList/dohomework/" +
            $"{Uri.EscapeDataString(recruitId)}/{Uri.EscapeDataString(courseId)}" +
            $"?studentExamId={Uri.EscapeDataString(studentTaskId)}&examId={Uri.EscapeDataString(examId)}");
    }

    public static bool AllowsDetailUri(Uri uri)
    {
        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        var host = uri.Host.ToLowerInvariant();
        return host == "zhihuishu.com" || host.EndsWith(".zhihuishu.com", StringComparison.Ordinal) ||
               host == "cloudapi.polymas.com";
    }

    private static readonly HashSet<string> SensitiveQueryKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ticket", "pwd", "enc", "secretstr", "token", "auth",
    };

    /// <summary>剥离敏感查询参数，仅保留适合落盘缓存的脱敏 URI。</summary>
    public static Uri? SanitizeCanonicalUri(Uri? uri)
    {
        if (uri is null) return null;
        if (string.IsNullOrEmpty(uri.Query)) return uri;
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair =>
            {
                var index = pair.IndexOf('=');
                var key = index >= 0 ? pair[..index] : pair;
                return !SensitiveQueryKeys.Contains(Uri.UnescapeDataString(key.Replace('+', ' ')));
            })
            .ToList();
        if (query.Count == 0)
        {
            return new UriBuilder(uri) { Query = string.Empty }.Uri;
        }
        return new UriBuilder(uri) { Query = string.Join('&', query) }.Uri;
    }
}
