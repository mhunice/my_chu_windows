using System.Text.Json;

namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>
/// 本地课表缓存：按学期分别保存在 schedules/{学期键}.json，active-semester.txt 记录当前学期。
/// 兼容旧的 schedule.json：首次读取时迁移到新位置（并迁移对应的个人层文件）。
/// </summary>
public static class ScheduleStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
    };

    private static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyCHU");
    private static string ArchiveDirectory => Path.Combine(DataDirectory, "schedules");
    private static string ActiveFilePath => Path.Combine(DataDirectory, "active-semester.txt");
    private static string LegacyFilePath => Path.Combine(DataDirectory, "schedule.json");

    /// <summary>学期 id → 文件名安全键（空学期用 default）。</summary>
    public static string SemesterKey(string? semesterId)
    {
        var raw = (semesterId ?? string.Empty).Trim();
        if (raw.Length == 0) return "default";
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
    }

    /// <summary>按来源区分存储键：个人课表用学期键，班级课表追加 -class。</summary>
    public static string ScopeKey(string? semesterId, bool administrativeClass) =>
        SemesterKey(semesterId) + (administrativeClass ? "-class" : string.Empty);

    /// <summary>读取当前激活学期的课表（兼容旧 schedule.json 并在首次读取时迁移）。</summary>
    public static async Task<AcademicSchedule?> LoadAsync()
    {
        try
        {
            if (File.Exists(ActiveFilePath))
            {
                var key = (await File.ReadAllTextAsync(ActiveFilePath)).Trim();
                if (key.Length > 0)
                {
                    var active = await ReadFileAsync(Path.Combine(ArchiveDirectory, key + ".json"));
                    if (active is not null) return active;
                }
            }
            var legacy = await ReadFileAsync(LegacyFilePath);
            if (legacy is null) return null;
            await SaveAsync(legacy);
            await PersonalScheduleStore.MigrateLegacyAsync(legacy.SemesterId);
            return legacy;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>按学期读取已缓存的课表（不存在返回 null）。</summary>
    public static Task<AcademicSchedule?> LoadAsync(string semesterId) =>
        LoadAsync(semesterId, administrativeClass: false);

    public static Task<AcademicSchedule?> LoadAsync(string semesterId, bool administrativeClass) =>
        ReadFileAsync(Path.Combine(ArchiveDirectory, ScopeKey(semesterId, administrativeClass) + ".json"));

    public static Task SaveAsync(AcademicSchedule schedule) =>
        SaveAsync(schedule, administrativeClass: false);

    public static async Task SaveAsync(AcademicSchedule schedule, bool administrativeClass)
    {
        Directory.CreateDirectory(ArchiveDirectory);
        var key = ScopeKey(schedule.SemesterId, administrativeClass);
        var target = Path.Combine(ArchiveDirectory, key + ".json");
        var json = JsonSerializer.Serialize(schedule, SerializerOptions);
        var temporary = target + ".tmp";
        await File.WriteAllTextAsync(temporary, json);
        File.Move(temporary, target, overwrite: true);
        if (!administrativeClass)
        {
            await File.WriteAllTextAsync(ActiveFilePath, key);
        }
    }

    private static async Task<AcademicSchedule?> ReadFileAsync(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var json = await File.ReadAllTextAsync(path);
            var schedule = JsonSerializer.Deserialize<AcademicSchedule>(json, SerializerOptions);
            return schedule is { Entries.Count: > 0 } ? schedule : null;
        }
        catch
        {
            return null;
        }
    }

    public static Task ClearAsync()
    {
        try
        {
            if (File.Exists(LegacyFilePath)) File.Delete(LegacyFilePath);
        }
        catch
        {
            // A failed delete only leaves a stale cache.
        }
        return Task.CompletedTask;
    }
}
