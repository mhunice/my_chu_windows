using System.Globalization;

namespace MyChu_WinUI.Features.AcademicGrades;

public sealed record GradeEnrollmentSummary(
    string CourseCount,
    string TotalCredits,
    string AverageGpa);

public sealed record GradeTermSummary(
    string AcademicYear,
    string Semester,
    string CourseCount,
    string TotalCredits,
    string AverageGpa)
{
    public string Label => $"{AcademicYear} 学年{Semester} 学期";
}

public sealed record CourseGrade(
    string Scope,
    string Term,
    string CourseSequence,
    string CourseCode,
    string CourseName,
    string Category,
    string Credit,
    string MidtermScore,
    string FinalExamScore,
    string UsualScore,
    string TotalScore,
    string LabScore,
    string FinalScore,
    string GradePoint,
    string MakeupScore = "",
    string RetakeStatus = "",
    string Teacher = "",
    string ScoreSystem = "",
    string Note = "")
{
    public bool IsMajor => Scope == "主修";

    public string DisplayTerm => string.IsNullOrWhiteSpace(Term) ? "未分学期" : Term;

    public string FinalScoreDisplay =>
        string.IsNullOrWhiteSpace(FinalScore) ? "—" : FinalScore;

    public string GradePointDisplay =>
        string.IsNullOrWhiteSpace(GradePoint) ? "—" : GradePoint;
}

public sealed class GradeReport
{
    public GradeEnrollmentSummary? EnrollmentSummary { get; init; }
    public List<GradeTermSummary> TermSummaries { get; init; } = [];
    public List<CourseGrade> MajorGrades { get; init; } = [];
    public List<CourseGrade> MinorGrades { get; init; } = [];
    public string StatisticsAt { get; init; } = string.Empty;

    public IReadOnlyList<CourseGrade> AllGrades =>
        MajorGrades.Concat(MinorGrades).ToList();

    public string? WeightedGpaForTerm(string term)
    {
        return AcademicWeightedGpaCalculator.Calculate(
            MajorGrades.Where(grade => grade.Term == term));
    }
}

/// <summary>
/// Port of the ranking-GPA calculator in the Flutter model. The school already
/// supplies each course's grade point; only credit weighting and the three
/// excluded elective categories are applied here.
/// </summary>
public static class AcademicWeightedGpaCalculator
{
    public static readonly string[] ExcludedCourseCategories =
    [
        "科学探索与技术创新",
        "社会科学与公共责任",
        "经典阅读与写作沟通",
    ];

    public static bool IsExcludedCategory(string? category)
    {
        var normalized = (category ?? string.Empty).Trim();
        return ExcludedCourseCategories.Any(normalized.StartsWith);
    }

    public static string? Calculate(IEnumerable<CourseGrade> grades)
    {
        var weightedPoints = 0.0;
        var totalCredits = 0.0;

        foreach (var grade in grades)
        {
            if (IsExcludedCategory(grade.Category)) continue;

            if (!double.TryParse(
                    grade.Credit.Trim(),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var credit) ||
                !double.TryParse(
                    grade.GradePoint.Trim(),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var gradePoint) ||
                credit <= 0)
            {
                return null;
            }

            weightedPoints += gradePoint * credit;
            totalCredits += credit;
        }

        if (totalCredits <= 0) return null;
        // Keep decimal half-way cases (for example 2.675) on conventional
        // two-decimal rounding instead of exposing binary floating-point noise.
        var roundedHundredths = (int)Math.Round(
            weightedPoints / totalCredits * 100 + 1e-9,
            MidpointRounding.AwayFromZero);
        return (roundedHundredths / 100.0).ToString("F2", CultureInfo.InvariantCulture);
    }
}
