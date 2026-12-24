using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.FriendSchedule;

public sealed class FriendScheduleTransferException(string code) : Exception(code)
{
    public string Code { get; } = code;

    public new string Message => Code switch
    {
        "invalid_student_id" => "请填写正确的学号",
        "account_required" => "请先登录校园账号",
        "share_unavailable" => "分享已失效或已被领取",
        "rate_limited" => "操作太频繁，请稍后再试",
        "capacity_reached" or "inbox_full" => "收件空间已满，请先清理已有分享",
        "conflict" => "分享状态已变化，请刷新后重试",
        "invalid_document" => "课表数据无效",
        _ => "好友课表服务暂不可用",
    };
}

public sealed record FriendScheduleOutgoingShare(
    string ShareId, string RecipientStudentId, DateTimeOffset ExpiresAt);

public sealed record FriendScheduleInboxItem(string ShareId, DateTimeOffset ExpiresAt);

public sealed record FriendScheduleReceivedDocument(
    FriendScheduleDocument Document, DateTimeOffset ExpiresAt, bool Confirmed);

/// <summary>
/// 好友课表在线投递（对照 friend_schedule_transfer_service.dart）：
/// 通过 Supabase Edge Function schedule-shares 跨设备按学号收发，载荷用 AES-GCM 加密。
/// </summary>
public sealed class FriendScheduleTransferService
{
    public const string BaseUrl = "https://mychu.rinn.moe";
    private const string PublishableKey = "sb_publishable_AXK19YsJWBsofp8pi9LVBg_Z5GIlGaz";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static string StatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "friend-transfers.json");

    private sealed class TransferMeta
    {
        public string Direction { get; set; } = "in";
        public string ShareId { get; set; } = string.Empty;
        public string SenderStudentId { get; set; } = string.Empty;
        public string RecipientStudentId { get; set; } = string.Empty;
        public string Secret { get; set; } = string.Empty;
        public string Key { get; set; } = string.Empty;
        public long ExpiresUnix { get; set; }
        public bool Confirmed { get; set; }
    }

    public static bool IsStudentId(string? value) =>
        value is not null && Regex.IsMatch(value, "^[0-9]{6,20}$");

    private static string IdFor(string shareId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{BaseUrl}|{shareId}"))).ToLowerInvariant();

    public async Task<FriendScheduleOutgoingShare> CreateAsync(
        FriendScheduleDocument document, string senderStudentId, string recipientStudentId)
    {
        if (!IsStudentId(senderStudentId)) throw new FriendScheduleTransferException("account_required");
        if (!IsStudentId(recipientStudentId)) throw new FriendScheduleTransferException("invalid_student_id");
        var encoded = Encoding.UTF8.GetBytes(FriendScheduleFormat.Encode(document));
        if (!FriendScheduleValidator.ValidateBytes(encoded).IsValid)
        {
            throw new FriendScheduleTransferException("invalid_document");
        }
        var (shareId, key) = FriendScheduleTransferCipher.Create();
        var payload = new FriendScheduleTransferCipher(shareId, key).Encrypt(encoded);
        var secret = FriendScheduleTransferCipher.RandomToken();
        var body = await RequestAsync("create", new Dictionary<string, object?>
        {
            ["shareId"] = shareId,
            ["senderStudentId"] = senderStudentId,
            ["recipientStudentId"] = recipientStudentId,
            ["secret"] = secret,
            ["payload"] = payload,
            ["key"] = key,
        });
        if (!body.TryGetProperty("expiresAt", out var expiresValue) ||
            !DateTimeOffset.TryParse(expiresValue.GetString(), out var expiresAt))
        {
            throw new FriendScheduleTransferException("service_unavailable");
        }
        var metas = await LoadMetasAsync();
        metas[IdFor(shareId)] = new TransferMeta
        {
            Direction = "out",
            ShareId = shareId,
            SenderStudentId = senderStudentId,
            RecipientStudentId = recipientStudentId,
            Secret = secret,
            Key = key,
            ExpiresUnix = expiresAt.ToUnixTimeSeconds(),
        };
        await SaveMetasAsync(metas);
        return new FriendScheduleOutgoingShare(shareId, recipientStudentId, expiresAt);
    }

    public async Task<List<FriendScheduleInboxItem>> ListInboxAsync(
        string senderStudentId, string recipientStudentId)
    {
        if (!IsStudentId(senderStudentId)) throw new FriendScheduleTransferException("invalid_student_id");
        if (!IsStudentId(recipientStudentId)) throw new FriendScheduleTransferException("account_required");
        var body = await RequestAsync("list", new Dictionary<string, object?>
        {
            ["senderStudentId"] = senderStudentId,
            ["recipientStudentId"] = recipientStudentId,
        });
        var items = new List<FriendScheduleInboxItem>();
        if (!body.TryGetProperty("items", out var raw) || raw.ValueKind != JsonValueKind.Array)
        {
            throw new FriendScheduleTransferException("invalid_document");
        }
        if (raw.GetArrayLength() > 500) throw new FriendScheduleTransferException("invalid_document");
        foreach (var item in raw.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new FriendScheduleTransferException("invalid_document");
            var shareId = item.TryGetProperty("shareId", out var shareValue) ? shareValue.GetString() ?? string.Empty : string.Empty;
            if (!Regex.IsMatch(shareId, "^[a-f0-9]{64}$")) throw new FriendScheduleTransferException("invalid_document");
            if (!item.TryGetProperty("expiresAt", out var expiresValue) ||
                !DateTimeOffset.TryParse(expiresValue.GetString(), out var expiresAt))
            {
                throw new FriendScheduleTransferException("invalid_document");
            }
            items.Add(new FriendScheduleInboxItem(shareId, expiresAt));
        }
        return items;
    }

    public async Task<FriendScheduleReceivedDocument> ReceiveAsync(
        string shareId, string senderStudentId, string recipientStudentId, DateTimeOffset expiresAt)
    {
        if (!IsStudentId(senderStudentId) || !Regex.IsMatch(shareId, "^[a-f0-9]{64}$"))
        {
            throw new FriendScheduleTransferException("invalid_student_id");
        }
        if (!IsStudentId(recipientStudentId)) throw new FriendScheduleTransferException("account_required");
        if (expiresAt <= DateTimeOffset.UtcNow) throw new FriendScheduleTransferException("share_unavailable");
        var id = IdFor(shareId);
        var metas = await LoadMetasAsync();
        if (!metas.TryGetValue(id, out var meta) || meta.Direction != "in")
        {
            meta = new TransferMeta
            {
                Direction = "in",
                ShareId = shareId,
                SenderStudentId = senderStudentId,
                RecipientStudentId = recipientStudentId,
                Secret = FriendScheduleTransferCipher.RandomToken(),
                ExpiresUnix = expiresAt.ToUnixTimeSeconds(),
            };
            metas[id] = meta;
            await SaveMetasAsync(metas);
        }
        var body = await RequestAsync("claim", new Dictionary<string, object?>
        {
            ["shareId"] = shareId,
            ["senderStudentId"] = senderStudentId,
            ["recipientStudentId"] = recipientStudentId,
            ["secret"] = meta.Secret,
        });
        var payload = body.TryGetProperty("payload", out var payloadValue) ? payloadValue.GetString() ?? string.Empty : string.Empty;
        var key = body.TryGetProperty("key", out var keyValue) ? keyValue.GetString() ?? string.Empty : string.Empty;
        byte[] plain;
        try
        {
            plain = new FriendScheduleTransferCipher(shareId, key).Decrypt(payload);
        }
        catch
        {
            throw new FriendScheduleTransferException("invalid_document");
        }
        var validation = FriendScheduleValidator.ValidateBytes(plain);
        if (!validation.IsValid) throw new FriendScheduleTransferException("invalid_document");
        return new FriendScheduleReceivedDocument(validation.Document!, expiresAt, meta.Confirmed);
    }

    public async Task ConfirmAsync(string shareId)
    {
        var id = IdFor(shareId);
        var metas = await LoadMetasAsync();
        if (!metas.TryGetValue(id, out var meta)) return;
        try
        {
            await RequestAsync("confirm", new Dictionary<string, object?>
            {
                ["shareId"] = meta.ShareId,
                ["senderStudentId"] = meta.SenderStudentId,
                ["recipientStudentId"] = meta.RecipientStudentId,
                ["secret"] = meta.Secret,
            });
        }
        catch (FriendScheduleTransferException error) when (error.Code == "share_unavailable")
        {
            // 已过期/已撤销同样视为确认完成。
        }
        meta.Confirmed = true;
        await SaveMetasAsync(metas);
    }

    public async Task RevokeAsync(string shareId)
    {
        var id = IdFor(shareId);
        var metas = await LoadMetasAsync();
        if (!metas.TryGetValue(id, out var meta) || meta.Direction != "out") return;
        try
        {
            await RequestAsync("revoke", new Dictionary<string, object?>
            {
                ["shareId"] = meta.ShareId,
                ["senderStudentId"] = meta.SenderStudentId,
                ["recipientStudentId"] = meta.RecipientStudentId,
                ["secret"] = meta.Secret,
            });
        }
        catch (FriendScheduleTransferException error) when (error.Code == "share_unavailable")
        {
        }
        metas.Remove(id);
        await SaveMetasAsync(metas);
    }

    private static async Task<JsonElement> RequestAsync(
        string action, Dictionary<string, object?> fields)
    {
        var payload = new Dictionary<string, object?>(fields) { ["action"] = action };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/functions/v1/schedule-shares");
        request.Headers.TryAddWithoutValidation("apikey", PublishableKey);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request);
        }
        catch
        {
            throw new FriendScheduleTransferException("service_unavailable");
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(text);
            }
            catch
            {
                throw new FriendScheduleTransferException("service_unavailable");
            }
            using (document)
            {
                var root = document.RootElement;
                if (!response.IsSuccessStatusCode)
                {
                    var code = root.ValueKind == JsonValueKind.Object &&
                               root.TryGetProperty("code", out var codeValue) &&
                               codeValue.ValueKind == JsonValueKind.String
                        ? codeValue.GetString()
                        : null;
                    throw new FriendScheduleTransferException(
                        code is "share_unavailable" or "rate_limited" or "capacity_reached" or "conflict"
                            ? code
                            : "service_unavailable");
                }
                return root.Clone();
            }
        }
    }

    private static async Task<Dictionary<string, TransferMeta>> LoadMetasAsync()
    {
        try
        {
            if (!File.Exists(StatePath)) return new Dictionary<string, TransferMeta>(StringComparer.Ordinal);
            var map = JsonSerializer.Deserialize<Dictionary<string, TransferMeta>>(
                await File.ReadAllTextAsync(StatePath));
            return map is null
                ? new Dictionary<string, TransferMeta>(StringComparer.Ordinal)
                : new Dictionary<string, TransferMeta>(map, StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, TransferMeta>(StringComparer.Ordinal);
        }
    }

    private static async Task SaveMetasAsync(Dictionary<string, TransferMeta> metas)
    {
        try
        {
            await Gate.WaitAsync();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
                var temporary = StatePath + ".tmp";
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(metas));
                File.Move(temporary, StatePath, overwrite: true);
            }
            finally
            {
                Gate.Release();
            }
        }
        catch
        {
        }
    }
}
