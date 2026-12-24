namespace MyChu_WinUI.Features.Chaoxing;

public enum ChaoxingSection { Courses, Assignments, Exams, Notices }

public enum ChaoxingTaskStatus { Pending, Submitted, Graded, Returned, NotOpen, Closed, Unknown }

public enum ChaoxingTimeQuality { Exact, Estimated, Unknown }

public enum ChaoxingFailure
{
    NotSignedIn,
    Authentication,
    Verification,
    Unavailable,
    InvalidResponse,
    Rejected,
}

public enum ChaoxingSessionStatus { SignedOut, Available, Unavailable }

public sealed class ChaoxingException : Exception
{
    public ChaoxingException(ChaoxingFailure kind, string? overrideMessage = null)
        : base(overrideMessage ?? MessageFor(kind))
    {
        Kind = kind;
    }

    public ChaoxingFailure Kind { get; }

    public static string MessageFor(ChaoxingFailure kind) => kind switch
    {
        ChaoxingFailure.NotSignedIn => "请先登录学习通账号。",
        ChaoxingFailure.Authentication => "学习通登录已失效，请重新登录。",
        ChaoxingFailure.Verification => "学习通需要安全验证，请打开官方页面完成验证后重试。",
        ChaoxingFailure.Unavailable => "学习通暂时无法连接，请稍后重试。",
        ChaoxingFailure.InvalidResponse => "学习通返回了无法识别的数据，请打开官方页面查看。",
        ChaoxingFailure.Rejected => "请先同意用户协议后再使用学习通。",
        _ => "学习通请求失败。",
    };
}

public sealed record ChaoxingItem(
    string Id,
    string Title,
    string CourseName,
    ChaoxingTaskStatus Status,
    string StatusText,
    DateTimeOffset? At,
    ChaoxingTimeQuality TimeQuality,
    Uri? CanonicalUri,
    Uri? LaunchUri,
    bool Unread)
{
    public Uri? EffectiveUri => LaunchUri ?? CanonicalUri;

    public bool NeedsAction =>
        Status is ChaoxingTaskStatus.Pending or ChaoxingTaskStatus.Returned;
}

public sealed record ChaoxingPageData(
    IReadOnlyList<ChaoxingItem> Items,
    DateTimeOffset FetchedAt,
    string? Cursor);

public sealed record ChaoxingNoticeAttachment(string Name, Uri Uri);

public sealed record ChaoxingNoticeDetail(string Text, IReadOnlyList<ChaoxingNoticeAttachment> Attachments);

public sealed record ChaoxingSessionState(
    ChaoxingSessionStatus Status,
    string? Uid,
    string? DisplayName)
{
    public static readonly ChaoxingSessionState Initial =
        new(ChaoxingSessionStatus.SignedOut, null, null);

    public bool IsAuthenticated =>
        Status == ChaoxingSessionStatus.Available && Uid is not null;

    public bool HasIdentity =>
        Status != ChaoxingSessionStatus.SignedOut && Uid is not null;
}

public sealed record ChaoxingCookie(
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
        var cookieDomain = Domain.ToLowerInvariant();
        var domainMatches = HostOnly
            ? host == cookieDomain
            : host == cookieDomain || host.EndsWith("." + cookieDomain, StringComparison.Ordinal);
        if (!domainMatches) return false;
        var requestPath = uri.AbsolutePath.Length == 0 ? "/" : uri.AbsolutePath;
        if (Path == "/") return true;
        return requestPath == Path || requestPath.StartsWith(Path + "/", StringComparison.Ordinal);
    }
}

public sealed record ChaoxingStoredSession(
    string Uid,
    string? DisplayName,
    DateTimeOffset SavedAt,
    IReadOnlyList<ChaoxingCookie> Cookies);

public sealed record ChaoxingCacheStats(long Bytes, int Files)
{
    public static readonly ChaoxingCacheStats Empty = new(0, 0);
}
