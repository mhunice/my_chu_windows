using System.Globalization;
using System.Text;
using System.Text.Json;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.PortalNotices;

public sealed record PortalNotice(
    string Id,
    string Title,
    string Department,
    string PublishedAt,
    string Column,
    string TagId,
    bool Pinned,
    bool Read);

public sealed record NoticeColumn(string TagId, string TagName);

public sealed record NoticeDetail(
    string MessageId,
    string TagId,
    string Title,
    string Department,
    string PublishedAt,
    string ContentHtml,
    bool Read);

/// <summary>
/// Port of the mobile campus notice API: signed bodies over the business
/// `token` header, list/columns/search/detail.
/// </summary>
public sealed class MobileCampusNoticeService
{
    private const string MessageBase = "https://app.chd.edu.cn/newsCampus/message";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
    };

    public async Task<List<PortalNotice>> FetchListPageAsync(
        int offset,
        string? tagId = null,
        string? theme = null,
        int limit = 10,
        CancellationToken cancellationToken = default)
    {
        var hasTag = !string.IsNullOrWhiteSpace(tagId);
        var param = new Dictionary<string, object?>
        {
            ["campusType"] = 1,
        };
        if (hasTag)
        {
            param["tagId"] = tagId;
            param["type"] = 1;
        }
        if (!string.IsNullOrWhiteSpace(theme)) param["theme"] = theme;
        param["offset"] = offset;
        param["wxCode"] = null;
        param["client"] = null;
        param["openId"] = null;
        var path = hasTag ? "getMessageListByTag.do" : "getMessageList.do";
        var decoded = await PostAsync(path, param, cancellationToken);
        if (!decoded.TryGetValue("messageList", out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
        {
            throw new MobileCampusApiException("公告列表格式异常");
        }
        var items = new List<PortalNotice>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            var id = GetPlain(row, "messageId");
            var title = GetPlain(row, "theme");
            if (id.Length == 0 || title.Length == 0) continue;
            items.Add(new PortalNotice(
                id,
                title,
                GetPlain(row, "messageFrom"),
                FormatEpoch(GetInt(row, "createTime")),
                GetPlain(row, "tagName"),
                GetPlain(row, "tagId"),
                GetInt(row, "isTop") == 1,
                GetInt(row, "isRead") == 1));
        }
        return items;
    }

    public async Task<List<NoticeColumn>> FetchColumnsAsync(
        CancellationToken cancellationToken)
    {
        var decoded = await PostAsync(
            "getMessageSummary.do",
            BaseParam(),
            cancellationToken);
        if (!decoded.TryGetValue("messageSummary", out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
        {
            throw new MobileCampusApiException("栏目摘要格式异常");
        }
        var columns = new List<NoticeColumn>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            if (GetInt(row, "type") == 2) continue;
            var tagId = GetPlain(row, "tagId");
            var tagName = GetPlain(row, "tagName");
            if (tagId.Length == 0 || tagName.Length == 0) continue;
            columns.Add(new NoticeColumn(tagId, tagName));
        }
        return columns;
    }

    public async Task<List<PortalNotice>> SearchAsync(
        string theme,
        CancellationToken cancellationToken)
    {
        var query = theme.Trim();
        if (query.Length == 0) return [];
        var param = BaseParam();
        param["theme"] = query;
        var decoded = await PostAsync("searchMessage.do", param, cancellationToken);
        if (!decoded.TryGetValue("list", out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var items = new List<PortalNotice>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            if (GetInt(row, "type") == 2) continue;
            var tagId = GetPlain(row, "tagId");
            var tagName = GetPlain(row, "tagName");
            var latest = GetPlain(row, "theme");
            if (tagId.Length == 0 || tagName.Length == 0 || latest.Length == 0) continue;
            items.Add(new PortalNotice(
                tagId,
                latest,
                tagName,
                string.Empty,
                tagName,
                tagId,
                false,
                false));
        }
        return items;
    }

    public async Task<NoticeDetail> FetchDetailAsync(
        string messageId,
        string tagId,
        CancellationToken cancellationToken)
    {
        var param = BaseParam();
        param["messageInfo"] = new Dictionary<string, object?>
        {
            ["isRead"] = 0,
            ["messageId"] = int.TryParse(messageId, out var id) ? id : 0,
            ["tagId"] = tagId,
        };
        var decoded = await PostAsync("getMessageInfo.do", param, cancellationToken);
        if (!decoded.TryGetValue("messageInfo", out var info) ||
            info.ValueKind != JsonValueKind.Object)
        {
            throw new MobileCampusApiException("公告正文格式异常");
        }
        return new NoticeDetail(
            GetPlain(info, "messageId"),
            GetPlain(info, "tagId"),
            GetPlain(info, "theme"),
            GetPlain(info, "messageFrom"),
            FormatEpoch(GetInt(info, "createTime")),
            GetPlain(info, "content"),
            GetInt(info, "isRead") == 1);
    }

    private static Dictionary<string, object?> BaseParam() => new()
    {
        ["campusType"] = 1,
        ["wxCode"] = null,
        ["client"] = null,
        ["openId"] = null,
    };

    private async Task<Dictionary<string, JsonElement>> PostAsync(
        string path,
        Dictionary<string, object?> param,
        CancellationToken cancellationToken)
    {
        var token = await MobileCampusSessionService.GetTokenAsync(cancellationToken);
        var body = MobileCampusRequestSigner.BuildSignedBodyJson(param);
        return await PostOnceAsync(path, body, token, cancellationToken);
    }

    private async Task<Dictionary<string, JsonElement>> PostOnceAsync(
        string path,
        string body,
        string token,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{MessageBase}/{path}")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("token", token);
        Dictionary<string, JsonElement> decoded;
        try
        {
            decoded = await SendAsync(request, cancellationToken);
        }
        catch (MobileCampusAuthException)
        {
            MobileCampusSessionService.Invalidate();
            var freshToken = await MobileCampusSessionService.GetTokenAsync(cancellationToken);
            using var retry = new HttpRequestMessage(
                HttpMethod.Post,
                $"{MessageBase}/{path}")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            retry.Headers.TryAddWithoutValidation("token", freshToken);
            decoded = await SendAsync(retry, cancellationToken);
        }
        return decoded;
    }

    private static async Task<Dictionary<string, JsonElement>> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        request.Headers.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/139.0 Mobile Safari/537.36 lantuMobilecampus lantuMC");
        request.Headers.TryAddWithoutValidation(
            "X-Requested-With", "com.lantu.MobileCampus.chd");
        request.Headers.TryAddWithoutValidation("Origin", "file://");
        request.Headers.TryAddWithoutValidation(
            "Accept", "application/json, text/plain, */*");
        using var response = await Client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized
            or System.Net.HttpStatusCode.Forbidden ||
            ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400))
        {
            throw new MobileCampusAuthException();
        }
        if (!response.IsSuccessStatusCode)
        {
            throw new MobileCampusApiException(
                $"移动校园服务返回 HTTP {(int)response.StatusCode}");
        }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        if (LooksLikeAuthenticationPage(text))
        {
            throw new MobileCampusAuthException();
        }
        Dictionary<string, JsonElement>? decoded;
        try
        {
            decoded = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                text, JsonOptions);
        }
        catch (JsonException)
        {
            decoded = null;
        }
        if (decoded is null)
        {
            throw new MobileCampusApiException("移动校园服务返回了无法识别的数据");
        }
        ThrowIfFailed(decoded);
        return decoded;
    }

    private static void ThrowIfFailed(Dictionary<string, JsonElement> map)
    {
        if (map.TryGetValue("msgState", out var msgState) &&
            msgState.ValueKind == JsonValueKind.Number &&
            msgState.GetInt32() != 1)
        {
            var message = GetPlainFromMap(map, "msg");
            if (LooksLikeAuthMessage(message)) throw new MobileCampusAuthException();
            throw new MobileCampusApiException(
                message.Length == 0 ? "移动校园服务请求失败" : message);
        }
        if (map.TryGetValue("errcode", out var errcode) &&
            errcode.ValueKind == JsonValueKind.Number &&
            errcode.GetInt32() != 0)
        {
            var message = GetPlainFromMap(map, "errmsg");
            if (LooksLikeAuthMessage(message)) throw new MobileCampusAuthException();
            throw new MobileCampusApiException(
                message.Length == 0 ? "移动校园服务请求失败" : message);
        }
    }

    private static string GetPlainFromMap(
        Dictionary<string, JsonElement> map,
        string field)
    {
        return map.TryGetValue(field, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
    }

    private static bool LooksLikeAuthenticationPage(string raw)
    {
        var lower = raw.ToLowerInvariant();
        return lower.Contains("authserver/login") ||
               lower.Contains("统一身份认证") ||
               lower.Contains("cas login") ||
               lower.Contains("protocol/openid-connect") ||
               (lower.Contains("<html") && lower.Contains("登录"));
    }

    private static bool LooksLikeAuthMessage(string message)
    {
        var lower = message.ToLowerInvariant();
        return lower.Contains("login") ||
               lower.Contains("session") ||
               lower.Contains("token") ||
               message.Contains("登录") ||
               message.Contains("未登录") ||
               message.Contains("凭证") ||
               message.Contains("认证") ||
               message.Contains("无权限") ||
               message.Contains("无权");
    }

    private static string GetPlain(JsonElement element, string field)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(field, out var value))
        {
            return string.Empty;
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };
    }

    private static int GetInt(JsonElement element, string field)
    {
        var text = GetPlain(element, field);
        return int.TryParse(text, out var value) ? value : 0;
    }

    private static string FormatEpoch(int milliseconds)
    {
        if (milliseconds <= 0) return string.Empty;
        var east8 = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            .ToOffset(TimeSpan.FromHours(8));
        return east8.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }
}
