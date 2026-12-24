using System.Text.Json;
using MyChu_WinUI.Features.AcademicSchedule;

namespace MyChu_WinUI.Features.CourseRecord;

/// <summary>课程笔记（对照原版 CourseNote）：按课程键与日期键存放，本地账号数据。</summary>
public sealed record CourseNote(
    string Id,
    string CourseKey,
    string DayKey,
    string Text,
    DateTime CreatedAt,
    IReadOnlyList<string> Tags);

/// <summary>课程记录本地存储（%LOCALAPPDATA%\MyCHU\course-notes.json）。</summary>
public static class CourseRecordStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyCHU", "course-notes.json");

    /// <summary>对照原版 CourseRecordLocation.courseKeyFor。</summary>
    public static string CourseKeyFor(string semesterId, AcademicScheduleEntry entry)
    {
        var identity = !string.IsNullOrWhiteSpace(entry.CourseCode)
            ? entry.CourseCode.Trim().ToLowerInvariant()
            : $"{entry.CourseName.Trim().ToLowerInvariant()}|{entry.Teacher.Trim().ToLowerInvariant()}";
        return $"{semesterId}|{identity}";
    }

    public static string DayKey(DateOnly date) => date.ToString("yyyy-MM-dd");

    public static IReadOnlyList<string> NormalizeTags(string raw) => raw
        .Split([',', '，', '、', ';', '；', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
        .Select(tag => tag.Trim().TrimStart('#').Trim())
        .Where(tag => tag.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .ToList();

    public static async Task<List<CourseNote>> LoadAsync(string courseKey, string dayKey)
    {
        await Gate.WaitAsync();
        try
        {
            return (await ReadAllAsync())
                .Where(note => note.CourseKey == courseKey && note.DayKey == dayKey)
                .OrderBy(note => note.CreatedAt)
                .ToList();
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<CourseNote?> AddAsync(
        string courseKey, string dayKey, string text, string tags)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return null;
        var note = new CourseNote(
            Guid.NewGuid().ToString("N"), courseKey, dayKey, trimmed,
            DateTime.Now, NormalizeTags(tags));
        await Gate.WaitAsync();
        try
        {
            var all = await ReadAllAsync();
            all.Add(note);
            await WriteAllAsync(all);
            return note;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<bool> UpdateAsync(string id, string text, string tags)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return false;
        await Gate.WaitAsync();
        try
        {
            var all = await ReadAllAsync();
            var index = all.FindIndex(note => note.Id == id);
            if (index < 0) return false;
            all[index] = all[index] with { Text = trimmed, Tags = NormalizeTags(tags) };
            await WriteAllAsync(all);
            return true;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<bool> DeleteAsync(string id)
    {
        await Gate.WaitAsync();
        try
        {
            var all = await ReadAllAsync();
            var removed = all.RemoveAll(note => note.Id == id);
            if (removed == 0) return false;
            await WriteAllAsync(all);
            return true;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<bool> MoveAsync(string id, string targetCourseKey, string targetDayKey)
    {
        await Gate.WaitAsync();
        try
        {
            var all = await ReadAllAsync();
            var index = all.FindIndex(note => note.Id == id);
            if (index < 0) return false;
            all[index] = all[index] with { CourseKey = targetCourseKey, DayKey = targetDayKey };
            await WriteAllAsync(all);
            return true;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<List<CourseNote>> ReadAllAsync()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var json = await File.ReadAllTextAsync(FilePath);
            var notes = JsonSerializer.Deserialize<List<CourseNote>>(json, Options);
            return notes ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static async Task WriteAllAsync(List<CourseNote> notes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(notes, Options));
        File.Move(temporary, FilePath, overwrite: true);
    }
}
