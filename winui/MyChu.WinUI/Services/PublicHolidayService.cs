using System.Text.Json;

namespace MyChu_WinUI.Services;

public sealed record PublicHolidayDay(DateOnly Date, string Name, bool IsOffDay);

/// <summary>
/// 公共节假日数据（对照原版 public_holidays）：优先读取 24 小时内的内存/磁盘缓存，
/// 否则请求 holiday-cn 固定上游，其次用随包快照兜底。
/// </summary>
public sealed class PublicHolidayService
{
    private static readonly string[] RemoteBases =
    [
        "https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/",
        "https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/",
    ];

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(24);
    private static readonly Dictionary<int, YearCache> Memory = new();

    private sealed class YearCache
    {
        public DateTime FetchedAtUtc { get; init; }
        public List<PublicHolidayDay> Days { get; init; } = [];
    }

    public async Task<IReadOnlyList<PublicHolidayDay>> LoadRangeAsync(
        DateOnly start, DateOnly end, bool force, CancellationToken token)
    {
        var years = new HashSet<int>();
        for (var day = start; day <= end; day = day.AddDays(1)) years.Add(day.Year);
        var all = new List<PublicHolidayDay>();
        foreach (var year in years)
        {
            all.AddRange(await LoadYearAsync(year, force, token));
        }
        return all;
    }

    public async Task<IReadOnlyList<PublicHolidayDay>> LoadYearAsync(
        int year, bool force, CancellationToken token)
    {
        if (!force && Memory.TryGetValue(year, out var memory) &&
            DateTime.UtcNow - memory.FetchedAtUtc < CacheTtl && memory.Days.Count > 0)
        {
            return memory.Days;
        }

        var (stamp, diskDays) = await ReadDiskAsync(year);
        if (!force && stamp is { } cachedAt && DateTime.UtcNow - cachedAt < CacheTtl && diskDays.Count > 0)
        {
            Memory[year] = new YearCache { FetchedAtUtc = cachedAt, Days = diskDays };
            return diskDays;
        }

        foreach (var baseUrl in RemoteBases)
        {
            try
            {
                var body = await Http.GetStringAsync($"{baseUrl}{year}.json", token);
                var days = Parse(body, year);
                var now = DateTime.UtcNow;
                await WriteDiskAsync(year, now, days);
                Memory[year] = new YearCache { FetchedAtUtc = now, Days = days };
                return days;
            }
            catch
            {
                // 换下一个固定上游。
            }
        }

        var bundled = await ReadBundledAsync(year, token);
        if (bundled is not null)
        {
            Memory[year] = new YearCache { FetchedAtUtc = DateTime.MinValue, Days = bundled };
            return bundled;
        }
        return diskDays.Count > 0 ? diskDays : [];
    }

    private static string CachePath(int year) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU", $"public-holidays-{year}.json");

    private static async Task<(DateTime? FetchedAt, List<PublicHolidayDay> Days)> ReadDiskAsync(int year)
    {
        try
        {
            var path = CachePath(year);
            if (!File.Exists(path)) return (null, []);
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            var root = document.RootElement;
            var stamp = root.TryGetProperty("fetchedAtUtc", out var fetched) &&
                        fetched.TryGetDateTime(out var value)
                ? value
                : (DateTime?)null;
            var days = new List<PublicHolidayDay>();
            if (root.TryGetProperty("days", out var rawDays) && rawDays.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in rawDays.EnumerateArray())
                {
                    if (!item.TryGetProperty("date", out var dateText) ||
                        !item.TryGetProperty("name", out var nameText) ||
                        !item.TryGetProperty("isOffDay", out var offDay) ||
                        !DateOnly.TryParseExact(dateText.GetString(), "yyyy-MM-dd", out var date)) continue;
                    days.Add(new PublicHolidayDay(date, nameText.GetString() ?? string.Empty,
                        offDay.ValueKind == JsonValueKind.True));
                }
            }
            return (stamp, days);
        }
        catch
        {
            return (null, []);
        }
    }

    private static async Task WriteDiskAsync(int year, DateTime fetchedAtUtc, List<PublicHolidayDay> days)
    {
        try
        {
            var path = CachePath(year);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var payload = new Dictionary<string, object?>
            {
                ["fetchedAtUtc"] = fetchedAtUtc.ToString("O"),
                ["days"] = days.Select(day => new Dictionary<string, object?>
                {
                    ["date"] = day.Date.ToString("yyyy-MM-dd"),
                    ["name"] = day.Name,
                    ["isOffDay"] = day.IsOffDay,
                }).ToList(),
            };
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(payload));
        }
        catch
        {
            // 缓存写失败不影响本次结果。
        }
    }

    private static async Task<List<PublicHolidayDay>?> ReadBundledAsync(int year, CancellationToken token)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Holidays", $"{year}.json");
            if (!File.Exists(path)) return null;
            var body = await File.ReadAllTextAsync(path, token);
            return Parse(body, year);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>对照原版 PublicHolidayParser：严格校验年份、名称、日期与 isOffDay。</summary>
    public static List<PublicHolidayDay> Parse(string body, int expectedYear)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("year", out var yearValue) ||
            yearValue.ValueKind != JsonValueKind.Number ||
            yearValue.GetInt32() != expectedYear)
        {
            throw new FormatException("公共节假日公告年份无效");
        }
        if (!root.TryGetProperty("days", out var rawDays) || rawDays.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("公共节假日日期列表格式无效");
        }
        var days = new List<PublicHolidayDay>();
        foreach (var rawDay in rawDays.EnumerateArray())
        {
            if (rawDay.ValueKind != JsonValueKind.Object ||
                !rawDay.TryGetProperty("name", out var nameValue) ||
                nameValue.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(nameValue.GetString()) ||
                !rawDay.TryGetProperty("date", out var dateValue) ||
                dateValue.ValueKind != JsonValueKind.String ||
                !DateOnly.TryParseExact(dateValue.GetString(), "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date) ||
                !rawDay.TryGetProperty("isOffDay", out var offDayValue) ||
                offDayValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new FormatException("公共节假日数据格式无效");
            }
            days.Add(new PublicHolidayDay(date, nameValue.GetString()!.Trim(), offDayValue.GetBoolean()));
        }
        return days;
    }
}
