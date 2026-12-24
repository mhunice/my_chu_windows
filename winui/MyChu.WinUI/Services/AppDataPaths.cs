namespace MyChu_WinUI.Services;

/// <summary>Shared application-data root; an explicit test profile never falls back to real user data.</summary>
public static class AppDataPaths
{
    public static bool IsIsolated =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MYCHU_DATA_DIR"));

    public static string Root
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("MYCHU_DATA_DIR");
            if (configured is null)
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyCHU");
            }

            if (string.IsNullOrWhiteSpace(configured) || !Path.IsPathFullyQualified(configured))
            {
                throw new InvalidOperationException("MYCHU_DATA_DIR must be an absolute path.");
            }

            return Path.GetFullPath(configured);
        }
    }
}
