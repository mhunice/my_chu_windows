using System.Text.Json;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Features.AcademicExams;

/// <summary>
/// 考试页本地缓存：学期/批次目录与按学期、批次保存的考试列表。
/// 页面先展示缓存，再在后台静默刷新；网络失败时继续使用缓存。
/// </summary>
public static class ExamCache
{
    private sealed class CacheFile
    {
        public int Version { get; set; } = 1;
        public List<ExamSemesterOption> Semesters { get; set; } = [];
        public List<ExamBatchOption> Batches { get; set; } = [];
        public string? DefaultSemesterId { get; set; }
        public Dictionary<string, List<ExamEntry>> Exams { get; set; } = [];
        public DateTimeOffset SavedAt { get; set; }
    }

    public sealed record Snapshot(
        List<ExamSemesterOption> Semesters,
        List<ExamBatchOption> Batches,
        string? DefaultSemesterId);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static string FilePath => Path.Combine(AppDataPaths.Root, "exam-cache.json");

    private static string Key(string? semesterId, string? batchId) =>
        $"{semesterId?.Trim() ?? string.Empty}|{(string.IsNullOrWhiteSpace(batchId) ? "0" : batchId.Trim())}";

    private static async Task<CacheFile?> ReadAsync()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var cache = JsonSerializer.Deserialize<CacheFile>(
                await File.ReadAllTextAsync(FilePath), Options);
            return cache;
        }
        catch
        {
            return null;
        }
    }

    private static async Task WriteAsync(CacheFile cache)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            cache.SavedAt = DateTimeOffset.UtcNow;
            var temporary = FilePath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(cache, Options));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch
        {
            // 缓存写入失败不影响网络查询。
        }
    }

    public static async Task<Snapshot?> LoadAsync()
    {
        await Gate.WaitAsync();
        try
        {
            var cache = await ReadAsync();
            if (cache is null || cache.Semesters.Count == 0) return null;
            return new Snapshot(cache.Semesters, cache.Batches, cache.DefaultSemesterId);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task SaveCatalogAsync(
        IReadOnlyList<ExamSemesterOption> semesters,
        IReadOnlyList<ExamBatchOption> batches,
        string? defaultSemesterId)
    {
        if (semesters.Count == 0) return;
        await Gate.WaitAsync();
        try
        {
            var cache = await ReadAsync() ?? new CacheFile();
            cache.Semesters = semesters.ToList();
            cache.Batches = batches.ToList();
            cache.DefaultSemesterId = defaultSemesterId;
            await WriteAsync(cache);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<List<ExamEntry>?> LoadExamsAsync(string? semesterId, string? batchId)
    {
        await Gate.WaitAsync();
        try
        {
            var cache = await ReadAsync();
            return cache is not null && cache.Exams.TryGetValue(Key(semesterId, batchId), out var exams)
                ? exams
                : null;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task SaveExamsAsync(
        string? semesterId,
        string? batchId,
        IReadOnlyList<ExamEntry> exams)
    {
        if (string.IsNullOrWhiteSpace(semesterId)) return;
        await Gate.WaitAsync();
        try
        {
            var cache = await ReadAsync() ?? new CacheFile();
            cache.Exams[Key(semesterId, batchId)] = exams.ToList();
            // 保留最近的若干组，避免长期切换积累无限缓存。
            if (cache.Exams.Count > 40)
            {
                foreach (var key in cache.Exams.Keys
                             .Where(key => cache.Exams.Count > 40)
                             .Take(Math.Max(0, cache.Exams.Count - 40))
                             .ToList())
                {
                    cache.Exams.Remove(key);
                }
            }
            await WriteAsync(cache);
        }
        finally
        {
            Gate.Release();
        }
    }
}
