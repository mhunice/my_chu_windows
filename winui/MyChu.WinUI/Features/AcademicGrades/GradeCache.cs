using System.Text.Json;

namespace MyChu_WinUI.Features.AcademicGrades;

/// <summary>
/// Mirrors the Flutter grade cache: a fresh result is reused for 15 minutes,
/// and a persisted result remains available for 7 days across restarts.
/// </summary>
public static class GradeCache
{
    private static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU",
        "grades.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IgnoreReadOnlyProperties = true,
        WriteIndented = false,
    };

    public static TimeSpan FreshFor { get; } = TimeSpan.FromMinutes(15);
    public static TimeSpan PersistFor { get; } = TimeSpan.FromDays(7);

    public static async Task<GradeCacheEntry?> LoadAsync()
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            var json = await File.ReadAllTextAsync(CachePath);
            var entry = JsonSerializer.Deserialize<GradeCacheEntry>(json, JsonOptions);
            if (entry?.Report is null) return null;
            var age = DateTimeOffset.UtcNow - entry.FetchedAt;
            if (age > PersistFor)
            {
                File.Delete(CachePath);
                return null;
            }
            return new GradeCacheEntry
            {
                FetchedAt = entry.FetchedAt,
                Report = entry.Report,
            };
        }
        catch
        {
            return null;
        }
    }

    public static async Task SaveAsync(GradeReport report)
    {
        try
        {
            var directory = Path.GetDirectoryName(CachePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var entry = new GradeCacheEntry
            {
                FetchedAt = DateTimeOffset.UtcNow,
                Report = report,
            };
            var json = JsonSerializer.Serialize(entry, JsonOptions);
            var temporary = CachePath + ".tmp";
            await File.WriteAllTextAsync(temporary, json);
            File.Move(temporary, CachePath, overwrite: true);
        }
        catch
        {
        }
    }
}

public sealed class GradeCacheEntry
{
    public DateTimeOffset FetchedAt { get; set; }
    public GradeReport? Report { get; set; }
}
