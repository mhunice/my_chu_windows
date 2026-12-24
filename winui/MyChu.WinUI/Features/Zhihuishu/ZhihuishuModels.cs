namespace MyChu_WinUI.Features.Zhihuishu;

public enum ZhihuishuSection { Courses, Assignments, Exams }

public enum ZhihuishuCourseKind { Smart, Shared, Flipped }

public enum ZhihuishuTaskStatus { Pending, Returned, Completed, NeedsCheck }

public enum ZhihuishuExamMode { None, Online, Room, Offline }

public enum ZhihuishuFailure
{
    PrivacyNotAccepted,
    NotSignedIn,
    CampusAuthExpired,
    UnboundAccount,
    Authentication,
    RateLimited,
    Malformed,
    Unavailable,
}

public sealed class ZhihuishuException : Exception
{
    public ZhihuishuException(ZhihuishuFailure kind, string? overrideMessage = null)
        : base(overrideMessage ?? MessageFor(kind))
    {
        Kind = kind;
    }

    public ZhihuishuFailure Kind { get; }

    public static string MessageFor(ZhihuishuFailure kind) => kind switch
    {
        ZhihuishuFailure.PrivacyNotAccepted => "请先同意用户协议后再使用智慧树。",
        ZhihuishuFailure.NotSignedIn => "请先登录校园统一身份账号。",
        ZhihuishuFailure.CampusAuthExpired => "校园统一身份已过期，请重新登录后重试。",
        ZhihuishuFailure.UnboundAccount => "当前校园账号尚未绑定智慧树学生身份，请先在智慧树网页版完成绑定。",
        ZhihuishuFailure.Authentication => "智慧树登录态已失效，请刷新重试。",
        ZhihuishuFailure.RateLimited => "智慧树请求过于频繁，请稍后重试。",
        ZhihuishuFailure.Malformed => "智慧树返回了无法识别的数据，请打开网页版查看。",
        ZhihuishuFailure.Unavailable => "智慧树暂时无法连接，请稍后重试。",
        _ => "智慧树请求失败。",
    };
}

/// <summary>HTTP 传输响应（对照 Flutter ZhihuishuHttpResponse）。</summary>
public sealed record ZhihuishuHttpResponse(
    int StatusCode,
    string Body,
    string? Location,
    IReadOnlyList<string> SetCookieHeaders);

public sealed record ZhihuishuCourseItem(
    string Id,
    string CourseId,
    string ClassId,
    string RecruitId,
    ZhihuishuCourseKind Kind,
    string Name,
    string ClassName,
    string TeacherName,
    string TermOrStatusLabel,
    int? ProgressPercent,
    DateTimeOffset? StartAt,
    DateTimeOffset? EndAt,
    bool SupportsTaskLists,
    Uri? CanonicalUri,
    Uri? LaunchUri)
{
    public Uri? EffectiveUri => LaunchUri ?? CanonicalUri;
}

public sealed record ZhihuishuTaskItem(
    string Id,
    string TaskId,
    string ExamId,
    string CourseId,
    string ClassId,
    string RecruitId,
    ZhihuishuCourseKind CourseKind,
    string CourseName,
    string Title,
    bool IsExam,
    ZhihuishuTaskStatus Status,
    string RawStatusLabel,
    string KindLabel,
    DateTimeOffset? StartAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? LatestSubmitAt,
    DateTimeOffset? PeerReviewEndAt,
    string? Score,
    string? TotalScore,
    string ChapterLabel,
    int? ProblemNum,
    int? LimitMinutes,
    int? RemainCount,
    ZhihuishuExamMode ExamMode,
    string RoomAddress,
    string TeacherName,
    bool SupportsNativeDetail,
    Uri? CanonicalUri,
    Uri? LaunchUri)
{
    public Uri? EffectiveUri => LaunchUri ?? CanonicalUri;
    public bool NeedsAction => Status is ZhihuishuTaskStatus.Pending or ZhihuishuTaskStatus.Returned;
}

public sealed record ZhihuishuHomeworkAttachment(
    string Title,
    Uri Url,
    string FileType,
    long? SizeBytes,
    bool IsStudentSubmission);

public sealed record ZhihuishuQuestionSummary(
    string GroupTitle,
    string QuestionType,
    string StemText,
    string? ScoreText);

public sealed record ZhihuishuHomeworkLink(string Label, Uri Uri);

public sealed record ZhihuishuHomeworkDetail(
    string HomeworkId,
    string CourseId,
    string Title,
    string CourseName,
    string RequirementText,
    IReadOnlyList<ZhihuishuHomeworkLink> Links,
    DateTimeOffset? DueAt,
    string? ScoreText,
    bool Submitted,
    bool IsPaperHomework,
    IReadOnlyList<ZhihuishuHomeworkAttachment> TeacherAttachments,
    IReadOnlyList<ZhihuishuHomeworkAttachment> StudentAttachments,
    IReadOnlyList<ZhihuishuQuestionSummary> Questions);

public sealed record ZhihuishuShareHomeworkPage(IReadOnlyList<ZhihuishuTaskItem> Items, bool IsTruncated);

public sealed record ZhihuishuSectionPageData(
    ZhihuishuSection Section,
    DateTimeOffset FetchedAt,
    IReadOnlyList<ZhihuishuCourseItem> Courses,
    IReadOnlyList<ZhihuishuTaskItem> Tasks,
    IReadOnlyList<string> Warnings,
    bool IsTruncated)
{
    public bool IsEmpty => Section == ZhihuishuSection.Courses ? Courses.Count == 0 : Tasks.Count == 0;
}

public sealed record ZhihuishuSectionResult(
    ZhihuishuSectionPageData? Data,
    bool FromCache,
    ZhihuishuException? Error);

public sealed record ZhihuishuCookie(
    string Name,
    string Value,
    string Domain,
    bool HostOnly,
    string Path,
    DateTimeOffset? Expires,
    bool Secure,
    bool HttpOnly)
{
    public bool IsExpired(DateTimeOffset now) =>
        Expires is { } expires && expires.ToUniversalTime() <= now.ToUniversalTime();

    public bool Matches(Uri uri, DateTimeOffset now)
    {
        if (IsExpired(now)) return false;
        if (Secure && uri.Scheme != "https") return false;
        var host = uri.Host.ToLowerInvariant();
        var domain = Domain.ToLowerInvariant();
        if (HostOnly)
        {
            if (host != domain) return false;
        }
        else if (host != domain && !host.EndsWith("." + domain, StringComparison.Ordinal))
        {
            return false;
        }
        var requestPath = uri.AbsolutePath.Length == 0 ? "/" : uri.AbsolutePath;
        if (Path == "/") return true;
        if (requestPath == Path) return true;
        if (!requestPath.StartsWith(Path, StringComparison.Ordinal)) return false;
        return Path.EndsWith('/') ||
               (requestPath.Length > Path.Length && requestPath[Path.Length] == '/');
    }
}

public sealed record ZhihuishuStoredSession(
    string Uuid,
    string RealName,
    string SchoolId,
    DateTimeOffset SavedAt,
    IReadOnlyList<ZhihuishuCookie> Cookies);
