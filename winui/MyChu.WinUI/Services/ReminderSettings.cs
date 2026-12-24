using System.Text.Json;

namespace MyChu_WinUI.Services;

/// <summary>提醒设置（对照原版 TimeReminderService 的三个类别与默认值）。</summary>
public sealed class ReminderSettings
{
    public bool CourseEnabled { get; set; } = true;
    public int CourseAdvanceMinutes { get; set; } = 20;
    public bool ExamEnabled { get; set; } = true;
    public int ExamAdvanceHours { get; set; } = 24;
    public bool DeadlineEnabled { get; set; } = true;
    public int DeadlineAdvanceHours { get; set; } = 24;

    public const int CourseMin = 5, CourseMax = 120;
    public const int ExamMin = 1, ExamMax = 168;
    public const int DeadlineMin = 1, DeadlineMax = 168;

    public void Clamp()
    {
        CourseAdvanceMinutes = Math.Clamp(CourseAdvanceMinutes, CourseMin, CourseMax);
        ExamAdvanceHours = Math.Clamp(ExamAdvanceHours, ExamMin, ExamMax);
        DeadlineAdvanceHours = Math.Clamp(DeadlineAdvanceHours, DeadlineMin, DeadlineMax);
    }
}

public static class ReminderSettingsStore
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyCHU", "reminders.json");

    public static async Task<ReminderSettings> LoadAsync()
    {
        try
        {
            if (!File.Exists(FilePath)) return new ReminderSettings();
            var settings = JsonSerializer.Deserialize<ReminderSettings>(await File.ReadAllTextAsync(FilePath))
                ?? new ReminderSettings();
            settings.Clamp();
            return settings;
        }
        catch
        {
            return new ReminderSettings();
        }
    }

    public static async Task<bool> SaveAsync(ReminderSettings settings)
    {
        try
        {
            settings.Clamp();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, FilePath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
