using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyChu_WinUI.Features.FriendSchedule;

public sealed class FriendScheduleStoreException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed record FriendScheduleSnapshotEntry(
    string SemesterKey,
    string SemesterLabel,
    string SnapshotId,
    DateTimeOffset ExportedAt,
    DateTimeOffset ImportedAt,
    int CourseCount,
    string Digest);

public sealed record FriendScheduleFriend(
    string FriendId,
    string Name,
    IReadOnlyList<string> SourceIds,
    DateTimeOffset CreatedAt,
    IReadOnlyList<FriendScheduleSnapshotEntry> Semesters)
{
    public DateTimeOffset LatestImportedAt => Semesters.Count == 0
        ? CreatedAt
        : Semesters.Max(entry => entry.ImportedAt);
}

/// <summary>本地好友课表存储（简化版 friend_schedule_store.dart）：索引 + 每学期快照文件。</summary>
public sealed class FriendScheduleStore
{
    private sealed class IndexFile
    {
        [JsonPropertyName("friends")]
        public List<FriendRecord> Friends { get; set; } = [];
    }

    private sealed class FriendRecord
    {
        [JsonPropertyName("friendId")] public string FriendId { get; set; } = string.Empty;
        [JsonPropertyName("note")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("sourceIds")] public List<string> SourceIds { get; set; } = [];
        [JsonPropertyName("createdAt")] public DateTimeOffset CreatedAt { get; set; }
        [JsonPropertyName("semesters")] public List<SemesterRecord> Semesters { get; set; } = [];
    }

    private sealed class SemesterRecord
    {
        [JsonPropertyName("semesterKey")] public string SemesterKey { get; set; } = string.Empty;
        [JsonPropertyName("semesterLabel")] public string SemesterLabel { get; set; } = string.Empty;
        [JsonPropertyName("snapshotId")] public string SnapshotId { get; set; } = string.Empty;
        [JsonPropertyName("exportedAt")] public DateTimeOffset ExportedAt { get; set; }
        [JsonPropertyName("importedAt")] public DateTimeOffset ImportedAt { get; set; }
        [JsonPropertyName("courseCount")] public int CourseCount { get; set; }
        [JsonPropertyName("digest")] public string Digest { get; set; } = string.Empty;
    }

    private static readonly JsonSerializerOptions IndexOptions = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _root;

    public FriendScheduleStore(string? rootDirectory = null)
    {
        _root = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MyCHU", "friend_schedules");
    }

    private string IndexPath => Path.Combine(_root, "index.json");

    public async Task<List<FriendScheduleFriend>> ListFriendsAsync()
    {
        var index = await ReadIndexAsync();
        return index.Friends.Select(ToFriend).ToList();
    }

    public async Task<FriendScheduleDocument?> ReadSnapshotAsync(string snapshotId)
    {
        if (snapshotId.Length == 0 || snapshotId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        try
        {
            var path = Path.Combine(_root, snapshotId + ".json");
            if (!File.Exists(path)) return null;
            var bytes = await File.ReadAllBytesAsync(path);
            var validation = FriendScheduleValidator.ValidateBytes(bytes);
            return validation.Document;
        }
        catch
        {
            return null;
        }
    }

    public async Task<FriendScheduleFriend> ImportAsync(FriendScheduleDocument document, string friendName)
    {
        var name = NormalizeName(friendName);
        var index = await ReadIndexAsync();
        var record = index.Friends.FirstOrDefault(friend => friend.SourceIds.Contains(document.SourceId));
        if (record is null)
        {
            record = new FriendRecord
            {
                FriendId = FriendScheduleFormat.RandomToken(16),
                Name = name,
                SourceIds = [document.SourceId],
                CreatedAt = DateTimeOffset.UtcNow,
            };
            index.Friends.Add(record);
        }
        else if (record.Name != name && name.Length > 0)
        {
            record.Name = name;
        }

        var snapshotId = FriendScheduleFormat.RandomToken(16);
        Directory.CreateDirectory(_root);
        var snapshotPath = Path.Combine(_root, snapshotId + ".json");
        await File.WriteAllTextAsync(snapshotPath,
            JsonSerializer.Serialize(FriendScheduleFormat.ToJson(document), IndexOptions));

        var removed = record.Semesters
            .Where(entry => entry.SemesterKey == document.SemesterKey)
            .Select(entry => entry.SnapshotId)
            .ToList();
        record.Semesters.RemoveAll(entry => entry.SemesterKey == document.SemesterKey);
        record.Semesters.Add(new SemesterRecord
        {
            SemesterKey = document.SemesterKey,
            SemesterLabel = document.SemesterLabel,
            SnapshotId = snapshotId,
            ExportedAt = document.ExportedAt,
            ImportedAt = DateTimeOffset.UtcNow,
            CourseCount = document.CourseCount,
            Digest = FriendScheduleFormat.ContentDigest(document),
        });
        record.Semesters.Sort((left, right) => right.ImportedAt.CompareTo(left.ImportedAt));
        await WriteIndexAsync(index);
        foreach (var old in removed)
        {
            try
            {
                var oldPath = Path.Combine(_root, old + ".json");
                if (File.Exists(oldPath)) File.Delete(oldPath);
            }
            catch
            {
            }
        }
        return ToFriend(record);
    }

    public async Task<bool> RenameAsync(string friendId, string name)
    {
        var normalized = NormalizeName(name);
        if (normalized.Length == 0) return false;
        var index = await ReadIndexAsync();
        var record = index.Friends.FirstOrDefault(friend => friend.FriendId == friendId);
        if (record is null) return false;
        record.Name = normalized;
        await WriteIndexAsync(index);
        return true;
    }

    public async Task<bool> DeleteAsync(string friendId)
    {
        var index = await ReadIndexAsync();
        var record = index.Friends.FirstOrDefault(friend => friend.FriendId == friendId);
        if (record is null) return false;
        index.Friends.Remove(record);
        await WriteIndexAsync(index);
        foreach (var entry in record.Semesters)
        {
            try
            {
                var path = Path.Combine(_root, entry.SnapshotId + ".json");
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }
        return true;
    }

    private static string NormalizeName(string raw)
    {
        var cleaned = new string((raw ?? string.Empty)
            .Where(character => !char.IsControl(character))
            .ToArray()).Trim();
        return cleaned.Length <= FriendScheduleLimits.MaxFriendNameLength
            ? cleaned
            : cleaned[..FriendScheduleLimits.MaxFriendNameLength];
    }

    private static FriendScheduleFriend ToFriend(FriendRecord record) => new(
        record.FriendId,
        record.Name,
        record.SourceIds,
        record.CreatedAt,
        record.Semesters.Select(entry => new FriendScheduleSnapshotEntry(
            entry.SemesterKey, entry.SemesterLabel, entry.SnapshotId,
            entry.ExportedAt, entry.ImportedAt, entry.CourseCount, entry.Digest)).ToList());

    private async Task<IndexFile> ReadIndexAsync()
    {
        try
        {
            if (!File.Exists(IndexPath)) return new IndexFile();
            var index = JsonSerializer.Deserialize<IndexFile>(await File.ReadAllTextAsync(IndexPath), IndexOptions);
            return index ?? new IndexFile();
        }
        catch
        {
            return new IndexFile();
        }
    }

    private async Task WriteIndexAsync(IndexFile index)
    {
        Directory.CreateDirectory(_root);
        var temporary = IndexPath + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(index, IndexOptions));
        File.Move(temporary, IndexPath, overwrite: true);
    }
}
