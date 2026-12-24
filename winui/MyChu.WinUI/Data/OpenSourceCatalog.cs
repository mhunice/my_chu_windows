using System.Text.Json;

namespace MyChu_WinUI.Data;

public sealed record OpenSourceLink(string Id, string Title, string Url, string? Subtitle);

public sealed record OpenSourceDependency(string Name, string Purpose);

public sealed record OpenSourceAssetLicense(IReadOnlyList<string> Packages, string Asset);

/// <summary>开源信息目录（对照 Flutter OpenSourceCatalog / assets/data/open_source/catalog.json）。</summary>
public sealed class OpenSourceCatalog
{
    public string LicenseSummary { get; init; } = "本应用依照 Mozilla Public License 2.0 协议开源。";
    public string RepositoryUrl { get; init; } = "https://github.com/mhunice/my_chu_windows";
    public List<OpenSourceLink> Acknowledgements { get; init; } = [];
    public OpenSourceLink? HighlightedDependency { get; init; }
    public List<OpenSourceDependency> Dependencies { get; init; } = [];
    public List<OpenSourceAssetLicense> BundledAssetLicenses { get; init; } = [];

    public static async Task<OpenSourceCatalog> LoadAsync()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "open_source", "catalog.json");
            if (!File.Exists(path)) return new OpenSourceCatalog();
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var catalog = JsonSerializer.Deserialize<OpenSourceCatalog>(
                await File.ReadAllTextAsync(path), options);
            return catalog ?? new OpenSourceCatalog();
        }
        catch
        {
            return new OpenSourceCatalog();
        }
    }
}
