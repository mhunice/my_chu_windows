namespace MyChu_WinUI.Features.AcademicSchedule;

public sealed record AcademicSemesterOption(
    string Id,
    string Label,
    bool Selected);

public sealed record ShuweiSemesterContext(
    string SemesterId,
    string SemesterLabel,
    IReadOnlyList<AcademicSemesterOption> Semesters);

public sealed record AcademicScheduleEntry(
    string SourceId,
    string CourseSequence,
    string CourseCode,
    string CourseName,
    string Teacher,
    string Location,
    int Weekday,
    int StartPeriod,
    int EndPeriod,
    string WeeksText,
    IReadOnlyList<int> Weeks,
    IReadOnlyList<int> PracticeWeeks);

public sealed partial class AcademicSchedule
{
    public string SemesterId { get; init; } = string.Empty;
    public string SemesterLabel { get; init; } = string.Empty;
    public List<AcademicScheduleEntry> Entries { get; init; } = [];
    public int MaxWeek { get; init; } = 26;
    public DateTimeOffset ImportedAt { get; init; } = DateTimeOffset.Now;
    /// <summary>Personal additions/edits layered over the imported EAMS table.</summary>
    public List<PersonalScheduleEntry> PersonalEntries { get; init; } = [];
    /// <summary>Remote entries the user deleted from their personal view.</summary>
    public List<string> DeletedSourceIds { get; init; } = [];
}

/// <summary>Local personal entry; may replace or extend a remote one. SourceId empty for new.</summary>
public sealed class PersonalScheduleEntry
{
    public string SourceId { get; init; } = string.Empty;
    public string CourseName { get; init; } = string.Empty;
    public string Teacher { get; init; } = string.Empty;
    public string Location { get; init; } = string.Empty;
    public int Weekday { get; init; }
    public int StartPeriod { get; init; }
    public int EndPeriod { get; init; }
    public IReadOnlyList<int> Weeks { get; init; } = [];
    public PersonalScheduleEntry With(CourseName name, Teacher teacher, Location location) =>
        new()
        {
            SourceId = SourceId,
            CourseName = name.Value,
            Teacher = teacher.Value,
            Location = location.Value,
            Weekday = Weekday, StartPeriod = StartPeriod, EndPeriod = EndPeriod, Weeks = Weeks,
        };
}

public sealed record CourseName(string Value);
public sealed record Teacher(string Value);
public sealed record Location(string Value);

public static class AcademicScheduleExtensions
{
    /// <summary>Returns a copy layered with personal edits.</summary>
    public static AcademicSchedule WithPersonal(this AcademicSchedule schedule,
        List<PersonalScheduleEntry> entries, List<string> deleted) => new()
        {
            SemesterId = schedule.SemesterId,
            SemesterLabel = schedule.SemesterLabel,
            Entries = schedule.Entries,
            MaxWeek = schedule.MaxWeek,
            ImportedAt = schedule.ImportedAt,
            PersonalEntries = entries,
            DeletedSourceIds = deleted,
        };

    /// <summary>Personal additions/edits keyed for lookup, mirroring the personal source sheet.</summary>
    public static PersonalScheduleEntry? FindPersonal(this AcademicSchedule schedule, string sourceId) =>
        schedule.PersonalEntries.FirstOrDefault(p =>
            (p.SourceId.Length > 0 && p.SourceId == sourceId) ||
            (p.SourceId.Length == 0 && $"personal:{p.CourseName}:{p.Weekday}:{p.StartPeriod}" == sourceId));

    /// <summary>Merges the remote table with personal edits, mirroring the
    /// Flutter personal-source view: remote entries the user deleted are
    /// hidden; personal entries with a remote SourceId replace that entry.</summary>
    public static IReadOnlyList<AcademicScheduleEntry> EffectiveEntries(this AcademicSchedule schedule)
    {
        var deleted = schedule.DeletedSourceIds.ToHashSet(StringComparer.Ordinal);
        var personal = schedule.PersonalEntries.ToList();
        var replaced = personal.Where(p => p.SourceId.Length > 0)
            .Select(p => p.SourceId).ToHashSet(StringComparer.Ordinal);
        var result = new List<AcademicScheduleEntry>();
        foreach (var entry in schedule.Entries)
        {
            if (deleted.Contains(entry.SourceId)) continue;
            var replacement = personal.FirstOrDefault(p => p.SourceId == entry.SourceId);
            result.Add(replacement is null
                ? entry
                : replacement.ToEntry(entry.SourceId));
        }
        foreach (var addition in personal.Where(p => p.SourceId.Length == 0))
        {
            result.Add(addition.ToEntry("personal:" + addition.CourseName + ":" + addition.Weekday + ":" + addition.StartPeriod));
        }
        return result;
    }

    private static AcademicScheduleEntry ToEntry(this PersonalScheduleEntry p, string sourceId) => new(
        sourceId,
        string.Empty,
        string.Empty,
        p.CourseName,
        p.Teacher,
        p.Location,
        p.Weekday,
        p.StartPeriod,
        p.EndPeriod,
        string.Empty,
        p.Weeks,
        Array.Empty<int>());
}

public sealed record AcademicScheduleImportResult(
    AcademicSchedule Schedule,
    IReadOnlyList<AcademicSemesterOption> Semesters);
