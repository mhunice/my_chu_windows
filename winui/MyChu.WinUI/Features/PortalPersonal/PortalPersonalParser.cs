using System.Text.Json;

namespace MyChu_WinUI.Features.PortalPersonal;

/// <summary>信息门户卡片响应解析（对照 Flutter PortalApiParser）。</summary>
public static class PortalPersonalParser
{
    public const string PersonalDataCardId = "CUS_CARD_CHU_PERSONALDATA";
    public const string TaskCardId = "CUS_CARD_CHU_TODOTASK";
    public const string TaskCenterCardId = "SYS_CARD_MYTASK";

    private static readonly Dictionary<string, PortalInfoKind> KindsById = new(StringComparer.Ordinal)
    {
        ["eb825a9112134b5985b7070e7a326896"] = PortalInfoKind.CampusCard,
        ["ab21f2c2049f509813146b066e1a5d7e"] = PortalInfoKind.Email,
        ["401a3a23226c9a53b0f41a7049dff670"] = PortalInfoKind.Library,
    };

    private static readonly Dictionary<string, PortalInfoKind> KindsByTitle = new(StringComparer.Ordinal)
    {
        ["校园卡"] = PortalInfoKind.CampusCard,
        ["邮箱"] = PortalInfoKind.Email,
        ["图书借阅"] = PortalInfoKind.Library,
    };

    public static JsonDocument ParseResponseDocument(string body)
    {
        var text = body.StartsWith('\uFEFF') ? body[1..] : body;
        try
        {
            var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                throw new PortalApiException("门户数据格式异常");
            }
            return document;
        }
        catch (JsonException)
        {
            throw new PortalApiException("门户数据格式异常");
        }
    }

    public static string? DecodeJsonObjectText(string body, out JsonDocument? document)
    {
        document = null;
        var text = body.StartsWith('\uFEFF') ? body[1..] : body;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            var parsed = JsonDocument.Parse(text);
            if (parsed.RootElement.ValueKind == JsonValueKind.Object)
            {
                document = parsed;
                return null;
            }
            parsed.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool LooksLikeHtml(string body)
    {
        var lower = body.ToLowerInvariant();
        return lower.Contains("<!doctype") || lower.Contains("<html");
    }

    public static bool LooksLikeAuthenticationPage(string body)
    {
        var lower = body.ToLowerInvariant();
        return lower.Contains("authserver/login") ||
               lower.Contains("统一身份认证") ||
               lower.Contains("cas login") ||
               lower.Contains("protocol/openid-connect") ||
               (LooksLikeHtml(body) && lower.Contains("登录"));
    }

    public static void ThrowIfFailed(JsonElement map)
    {
        if (map.ValueKind != JsonValueKind.Object)
            throw new PortalApiException("门户数据格式异常");
        var errorCode = Text(map, "errcode");
        if (errorCode.Length > 0 && errorCode != "0" && map.TryGetProperty("errcode", out var errorValue) &&
            errorValue.ValueKind != JsonValueKind.Null)
        {
            var message = Text(map, "errmsg");
            if (LooksLikeAuthenticationFailure(message)) throw new PortalAuthenticationException(message);
            throw new PortalApiException(message.Length == 0 ? "门户服务请求失败" : message);
        }
        var code = Text(map, "code");
        if (code.Length > 0 && code != "0" && map.TryGetProperty("code", out var codeValue) &&
            codeValue.ValueKind != JsonValueKind.Null)
        {
            var message = Text(map, "msg");
            if (LooksLikeAuthenticationFailure(message)) throw new PortalAuthenticationException(message);
            throw new PortalApiException(message.Length == 0 ? "门户服务请求失败" : message);
        }
    }

    public static Dictionary<string, JsonElement> ParsePageCards(JsonElement root)
    {
        ThrowIfFailed(root);
        var data = Child(root, "data");
        var pageContext = Child(data, "pageContext");
        var pageInfo = Child(pageContext, "pageInfoEntity");
        var layout = DecodeNestedJson(Child(pageInfo, "cardLayout"));
        if (layout.ValueKind != JsonValueKind.Array)
            throw new PortalApiException("门户页面卡片配置格式异常");
        var cards = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        CollectPageCards(layout, cards);
        if (cards.Count == 0)
            throw new PortalApiException("门户页面卡片配置为空");
        return cards;
    }

    private static void CollectPageCards(JsonElement value, Dictionary<string, JsonElement> cards)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) CollectPageCards(item, cards);
            return;
        }
        if (value.ValueKind != JsonValueKind.Object) return;
        var id = Text(value, "cardId");
        var wid = Text(value, "cardWid");
        if (id.Length > 0 && wid.Length > 0) cards[id] = value.Clone();
        foreach (var property in value.EnumerateObject())
            CollectPageCards(property.Value, cards);
    }

    public static JsonElement DecodeNestedJson(JsonElement value)
    {
        var decoded = value;
        for (var index = 0; index < 3 && decoded.ValueKind == JsonValueKind.String; index++)
        {
            var text = (decoded.GetString() ?? string.Empty).Trim();
            if (text.Length == 0) return decoded;
            try
            {
                using var document = JsonDocument.Parse(text);
                decoded = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                return decoded;
            }
        }
        return decoded;
    }

    public static string ParseTaskCenterCardWid(JsonElement root)
    {
        ThrowIfFailed(root);
        var data = DecodeNestedJson(Child(root, "data"));
        var cardWid = Text(data, "mytask");
        if (cardWid.Length == 0)
            throw new PortalApiException("任务中心卡片配置格式异常");
        return cardWid;
    }

    public static List<PortalPersonalDataSeed> ParsePersonalSeeds(JsonElement root)
    {
        ThrowIfFailed(root);
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new PortalApiException("个人数据列表格式异常");
        var result = new List<PortalPersonalDataSeed>();
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var id = Text(item, "wid");
            var title = Text(item, "title");
            if (id.Length == 0 || title.Length == 0) continue;
            var extra = item.TryGetProperty("extraInfo", out var extraInfo) ? extraInfo.Clone()
                : JsonDocument.Parse("null").RootElement.Clone();
            result.Add(new PortalPersonalDataSeed(id, title, extra, Text(item, "mainInfo"),
                Text(item, "subInfo"), Bool(item, "needRetrieve", true)));
        }
        return result;
    }

    public static Dictionary<PortalInfoKind, PortalPersonalDataSeed> SelectPersonalDataSeeds(
        IEnumerable<PortalPersonalDataSeed> seeds)
    {
        var selected = new Dictionary<PortalInfoKind, PortalPersonalDataSeed>();
        foreach (var seed in seeds)
        {
            if (KindsById.TryGetValue(seed.Id, out var kind) ||
                KindsByTitle.TryGetValue(seed.Title, out kind))
            {
                selected[kind] = seed;
            }
        }
        return selected;
    }

    public static PortalPersonalInfo ParsePersonalInfo(JsonElement root, PortalInfoKind kind)
    {
        ThrowIfFailed(root);
        var data = Child(root, "data");
        return new PortalPersonalInfo(kind, Text(data, "title"), Text(data, "mainInfo"),
            Text(data, "subInfo"));
    }

    public static PortalPersonalInfo PersonalInfoFromSeed(PortalInfoKind kind, PortalPersonalDataSeed seed) =>
        new(kind, seed.Title, seed.MainInfo, seed.SubInfo);

    public static PortalPersonalInfo ParseTaskCenterSummary(JsonElement root)
    {
        ThrowIfFailed(root);
        var data = Child(root, "data");
        if (!data.TryGetProperty("taskInfo", out var taskInfo) || taskInfo.ValueKind != JsonValueKind.Array)
            throw new PortalApiException("任务中心数据格式异常");
        var todoCount = 0;
        var doneCount = 0;
        foreach (var item in taskInfo.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            todoCount += Int(item, "todoCount");
            doneCount += Int(item, "doneCount");
        }
        return new PortalPersonalInfo(PortalInfoKind.TaskCenter, "任务中心",
            todoCount == 0 ? "暂无待办任务" : $"待办 {todoCount} 项", $"已办 {doneCount} 项");
    }

    public sealed record PortalIdentity(string Uid, string Name, string Identity);

    public static PortalIdentity ParseIdentity(JsonElement root)
    {
        ThrowIfFailed(root);
        var data = root.TryGetProperty("data", out var inner) ? inner : root;
        foreach (var profile in ProfileMaps(data, 0))
        {
            var uid = Text(profile, "userAccount");
            if (uid.Length == 0) continue;
            return new PortalIdentity(uid, ExtractDisplayName(profile), ExtractIdentity(profile));
        }
        return new PortalIdentity("", "", "");
    }

    public static string ExtractIdentity(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "categoryName", "deptName" })
            {
                var identity = IdentityLabel(Text(value, key));
                if (identity.Length > 0) return identity;
            }
            foreach (var key in new[] { "data", "datas", "profile", "user", "account" })
            {
                if (!value.TryGetProperty(key, out var child)) continue;
                var identity = ExtractIdentity(child);
                if (identity.Length > 0) return identity;
            }
        }
        return string.Empty;
    }

    private static string IdentityLabel(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0) return string.Empty;
        var segments = value.Split(['/', '／', '|', '｜', '>', '＞'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var markers = new[]
        {
            "博士后", "博士研究生", "硕士研究生", "研究生", "本科生", "专科生", "留学生",
            "交换生", "教职工", "教师", "职工", "学生",
        };
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            if (markers.Any(marker => segments[i].Contains(marker, StringComparison.Ordinal)))
                return segments[i];
        }
        return segments.Length > 1 ? segments[^1] : value;
    }

    private static string ExtractDisplayName(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return string.Empty;
        foreach (var key in new[] { "name", "userName", "cn", "nickName", "nickname", "realname", "realName" })
        {
            var name = Text(value, key).Trim();
            if (name.Length > 0 && name is not "用户" and not "CHUer" and not "我在长大用户")
                return name;
        }
        foreach (var key in new[] { "data", "datas", "profile", "user", "account" })
        {
            if (!value.TryGetProperty(key, out var child)) continue;
            var name = ExtractDisplayName(child);
            if (name.Length > 0) return name;
        }
        return string.Empty;
    }

    private static IEnumerable<JsonElement> ProfileMaps(JsonElement value, int depth)
    {
        if (depth > 8) yield break;
        var decoded = DecodeNestedJson(value);
        if (decoded.ValueKind == JsonValueKind.Object)
        {
            yield return decoded;
            foreach (var property in decoded.EnumerateObject())
            {
                foreach (var child in ProfileMaps(property.Value, depth + 1)) yield return child;
            }
        }
        else if (decoded.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in decoded.EnumerateArray())
            {
                foreach (var child in ProfileMaps(item, depth + 1)) yield return child;
            }
        }
    }

    private static bool LooksLikeAuthenticationFailure(string message)
    {
        var lower = message.ToLowerInvariant();
        return lower.Contains("login") || lower.Contains("session") || lower.Contains("credential") ||
               lower.Contains("token") || message.Contains("登录") || message.Contains("未登录") ||
               message.Contains("凭证") || message.Contains("认证") || message.Contains("无权限") ||
               message.Contains("无权") || message.Contains("权限不足");
    }

    public static string Text(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object) return string.Empty;
        if (!element.TryGetProperty(key, out var value)) return string.Empty;
        return value.ValueKind switch
        {
            JsonValueKind.String => (value.GetString() ?? string.Empty).Trim(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            JsonValueKind.Null => string.Empty,
            _ => string.Empty,
        };
    }

    public static bool Bool(JsonElement element, string key, bool defaultValue)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value))
            return defaultValue;
        if (value.ValueKind == JsonValueKind.True) return true;
        if (value.ValueKind == JsonValueKind.False) return false;
        var text = value.ValueKind == JsonValueKind.String ? (value.GetString() ?? string.Empty).Trim().ToLowerInvariant()
            : value.ToString().Trim().ToLowerInvariant();
        if (text is "1" or "true") return true;
        if (text is "0" or "false") return false;
        return defaultValue;
    }

    private static int Int(JsonElement element, string key)
    {
        var text = Text(element, key);
        return int.TryParse(text, out var value) ? value : 0;
    }

    private static JsonElement Child(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value))
            return value;
        return JsonDocument.Parse("null").RootElement.Clone();
    }
}
