using System.Text.Json;

namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>个人层按学期分别保存（personal-{学期键}.json）；单次读写，失败保留上次的好文件。</summary>
public sealed class PersonalScheduleStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    private static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyCHU");
    private static string LegacyFilePath => Path.Combine(DataDirectory, "personal-schedule.json");

    private static string FilePathFor(string semesterId) => Path.Combine(
        DataDirectory, $"personal-{ScheduleStore.SemesterKey(semesterId)}.json");

    /// <summary>迁移旧版单层个人文件到指定学期（旧文件没有学期维度）。</summary>
    public static async Task MigrateLegacyAsync(string semesterId)
    {
        try
        {
            var target = FilePathFor(semesterId);
            if (File.Exists(target) || !File.Exists(LegacyFilePath)) return;
            Directory.CreateDirectory(DataDirectory);
            await File.WriteAllBytesAsync(target, await File.ReadAllBytesAsync(LegacyFilePath));
        }
        catch
        {
        }
    }

    public async Task<(List<PersonalScheduleEntry> Entries, List<string> Deleted)> LoadAsync(string semesterId)
    {
        try
        {
            var path = FilePathFor(semesterId);
            if (!File.Exists(path)) return ([], []);
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            var entries = new List<PersonalScheduleEntry>();
            foreach (var item in document.RootElement.GetProperty("entries").EnumerateArray())
            {
                entries.Add(new PersonalScheduleEntry
                {
                    SourceId = item.GetProperty("sourceId").GetString() ?? string.Empty,
                    CourseName = item.GetProperty("courseName").GetString() ?? string.Empty,
                    Teacher = item.TryGetProperty("teacher", out var t) ? t.GetString() ?? string.Empty : string.Empty,
                    Location = item.TryGetProperty("location", out var l) ? l.GetString() ?? string.Empty : string.Empty,
                    Weekday = item.GetProperty("weekday").GetInt32(),
                    StartPeriod = item.GetProperty("startPeriod").GetInt32(),
                    EndPeriod = item.GetProperty("endPeriod").GetInt32(),
                    Weeks = item.GetProperty("weeks").EnumerateArray().Select(w => w.GetInt32()).ToList(),
                });
            }
            var deleted = document.RootElement.GetProperty("deletedSourceIds")
                .EnumerateArray().Select(d => d.GetString() ?? string.Empty).Where(s => s.Length > 0).ToList();
            return (entries, deleted);
        }
        catch { return ([], []); }
    }

    public async Task<bool> SaveAsync(List<PersonalScheduleEntry> entries, List<string> deleted, string semesterId)
    {
        try
        {
            var path = FilePathFor(semesterId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var payload = new Dictionary<string, object?>
            {
                ["version"] = 2,
                ["semesterId"] = semesterId,
                ["entries"] = entries.Select(p => new Dictionary<string, object?>
                {
                    ["sourceId"] = p.SourceId,
                    ["courseName"] = p.CourseName,
                    ["teacher"] = p.Teacher,
                    ["location"] = p.Location,
                    ["weekday"] = p.Weekday,
                    ["startPeriod"] = p.StartPeriod,
                    ["endPeriod"] = p.EndPeriod,
                    ["weeks"] = p.Weeks,
                }).ToList(),
                ["deletedSourceIds"] = deleted,
            };
            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(payload, Options));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch { return false; }
    }
}
