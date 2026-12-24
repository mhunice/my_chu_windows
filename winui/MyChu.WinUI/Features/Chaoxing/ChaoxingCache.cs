using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyChu_WinUI.Features.Chaoxing;

/// <summary>学习通本地缓存：按 UID 哈希隔离，磁盘保留 7 天，新鲜窗口 2 分钟。</summary>
public sealed class ChaoxingCache
{
    public static readonly TimeSpan FreshWindow = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "chaoxing");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class WirePage
    {
        public List<WireItem> Items { get; set; } = [];
        public string FetchedAt { get; set; } = "";
        public string? Cursor { get; set; }
    }

    private sealed class WireItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Course { get; set; } = "";
        public string Status { get; set; } = "";
        public string StatusText { get; set; } = "";
        public string? At { get; set; }
        public string Quality { get; set; } = "";
        public string? Uri { get; set; }
        public bool Unread { get; set; }
    }

    private static string AccountDirectory(string uid) =>
        Path.Combine(Root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid))).ToLowerInvariant());

    private static string SectionPath(string uid, ChaoxingSection section) =>
        Path.Combine(AccountDirectory(uid), section.ToString().ToLowerInvariant() + ".json");

    public static bool IsFresh(ChaoxingPageData data, DateTimeOffset now) =>
        now.ToUniversalTime() - data.FetchedAt.ToUniversalTime() < FreshWindow;

    public static async Task WriteSectionAsync(string uid, ChaoxingSection section, ChaoxingPageData data)
    {
        try
        {
            var directory = AccountDirectory(uid);
            Directory.CreateDirectory(directory);
            var wire = new WirePage
            {
                Items = data.Items.Select(item => new WireItem
                {
                    Id = item.Id,
                    Title = item.Title,
                    Course = item.CourseName,
                    Status = item.Status.ToString(),
                    StatusText = item.StatusText,
                    At = item.At?.ToUniversalTime().ToString("O"),
                    Quality = item.TimeQuality.ToString(),
                    Uri = item.CanonicalUri?.ToString(),
                    Unread = item.Unread,
                }).ToList(),
                FetchedAt = data.FetchedAt.ToUniversalTime().ToString("O"),
                Cursor = data.Cursor,
            };
            var json = JsonSerializer.Serialize(wire, JsonOptions);
            var path = SectionPath(uid, section);
            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, json);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            // 缓存写入失败不影响主流程。
        }
    }

    public static async Task<ChaoxingPageData?> ReadSectionAsync(string uid, ChaoxingSection section, DateTimeOffset now)
    {
        try
        {
            var path = SectionPath(uid, section);
            if (!File.Exists(path)) return null;
            var wire = JsonSerializer.Deserialize<WirePage>(await File.ReadAllTextAsync(path), JsonOptions);
            if (wire is null || !DateTimeOffset.TryParse(wire.FetchedAt, out var fetchedAt)) return null;
            if (now.ToUniversalTime() - fetchedAt.ToUniversalTime() > MaxAge)
            {
                File.Delete(path);
                return null;
            }
            var items = new List<ChaoxingItem>();
            foreach (var item in wire.Items)
            {
                if (!Enum.TryParse<ChaoxingTaskStatus>(item.Status, out var status)) status = ChaoxingTaskStatus.Unknown;
                if (!Enum.TryParse<ChaoxingTimeQuality>(item.Quality, out var quality)) quality = ChaoxingTimeQuality.Unknown;
                DateTimeOffset? at = null;
                if (!string.IsNullOrEmpty(item.At) && DateTimeOffset.TryParse(item.At, out var parsedAt)) at = parsedAt;
                Uri? uri = null;
                if (!string.IsNullOrEmpty(item.Uri)) Uri.TryCreate(item.Uri, UriKind.Absolute, out uri);
                items.Add(new ChaoxingItem(item.Id, item.Title, item.Course, status, item.StatusText, at,
                    quality, uri, null, item.Unread));
            }
            return new ChaoxingPageData(items, fetchedAt.ToUniversalTime(), wire.Cursor);
        }
        catch
        {
            return null;
        }
    }

    public static (long Bytes, int Files) Stats(string uid)
    {
        try
        {
            var directory = AccountDirectory(uid);
            if (!Directory.Exists(directory)) return (0, 0);
            long bytes = 0;
            var files = 0;
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                var info = new FileInfo(file);
                bytes += info.Length;
                files++;
            }
            return (bytes, files);
        }
        catch
        {
            return (0, 0);
        }
    }

    public static void Clear(string uid)
    {
        var directory = AccountDirectory(uid);
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
