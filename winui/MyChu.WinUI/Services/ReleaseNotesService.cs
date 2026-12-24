namespace MyChu_WinUI.Services;

public sealed record ReleaseNoteSection(string? Title, IReadOnlyList<string> Entries);

public sealed record AppRelease(string Version, string Date, IReadOnlyList<ReleaseNoteSection> Sections);

/// <summary>分别加载 Windows 客户端与 Android 原版日志，保留通用 Markdown 解析接口。</summary>
public static class ReleaseNotesService
{
    public static Task<List<AppRelease>> LoadAsync() => LoadFileAsync("WINDOWS_CHANGELOG.md");

    public static Task<List<AppRelease>> LoadUpstreamAsync() => LoadFileAsync("CHANGELOG.md");

    private static async Task<List<AppRelease>> LoadFileAsync(string fileName)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
            if (!File.Exists(path)) return [];
            return Parse(await File.ReadAllTextAsync(path));
        }
        catch
        {
            return [];
        }
    }

    public static List<AppRelease> Parse(string markdown)
    {
        var releases = new List<AppRelease>();
        string? version = null;
        var date = string.Empty;
        var sections = new List<ReleaseNoteSection>();
        string? sectionTitle = null;
        var entries = new List<string>();

        void FlushSection()
        {
            if (sectionTitle is not null || entries.Count > 0)
            {
                sections.Add(new ReleaseNoteSection(sectionTitle, entries.ToList()));
            }
            sectionTitle = null;
            entries = [];
        }

        void FlushRelease()
        {
            FlushSection();
            if (version is not null)
            {
                releases.Add(new AppRelease(version, date, sections.ToList()));
            }
            version = null;
            date = string.Empty;
            sections = [];
        }

        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("## [", StringComparison.Ordinal))
            {
                FlushRelease();
                var end = line.IndexOf(']');
                version = end > 4 ? line[4..end].Trim() : line[3..].Trim();
                var dash = line.IndexOf(" - ", StringComparison.Ordinal);
                date = dash >= 0 ? line[(dash + 3)..].Trim() : string.Empty;
                continue;
            }
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                FlushSection();
                sectionTitle = line[4..].Trim();
                continue;
            }
            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                var entry = line[2..].Trim();
                if (entry.Length > 0) entries.Add(entry);
            }
        }
        FlushRelease();
        return releases;
    }
}
