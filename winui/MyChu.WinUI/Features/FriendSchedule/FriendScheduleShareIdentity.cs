using System.Text.Json;

namespace MyChu_WinUI.Features.FriendSchedule;

/// <summary>分享来源标识（对照 friend_schedule_share_identity.dart）：按账号生成随机不透明 token。</summary>
public static class FriendScheduleShareIdentity
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", "friend-share-source.json");
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task<string> GetOrCreateAsync(string accountKey)
    {
        await Gate.WaitAsync();
        try
        {
            var map = await ReadAsync();
            if (map.TryGetValue(accountKey, out var existing) &&
                existing.Length > 0 && existing.Length <= FriendScheduleLimits.MaxSourceIdLength)
            {
                return existing;
            }
            var token = FriendScheduleFormat.RandomToken(16);
            map[accountKey] = token;
            await WriteAsync(map);
            return token;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<Dictionary<string, string>> ReadAsync()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Dictionary<string, string>(StringComparer.Ordinal);
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(
                await File.ReadAllTextAsync(FilePath));
            return map is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(map, StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static async Task WriteAsync(Dictionary<string, string> map)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(map));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch
        {
        }
    }
}
