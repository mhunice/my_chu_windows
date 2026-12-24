namespace MyChu_WinUI.Features.FitnessTest;

public enum FitnessGender
{
    Male,
    Female,
}

public enum FitnessGradeGroup
{
    Lower,
    Upper,
}

public enum FitnessGradeYear
{
    Freshman = 1,
    Sophomore = 2,
    Junior = 3,
    Senior = 4,
}

public enum FitnessItem
{
    Bmi,
    VitalCapacity,
    Sprint50m,
    SitAndReach,
    StandingJump,
    UpperStrength,
    EnduranceRun,
}

public enum FitnessGrade
{
    Excellent,
    Good,
    Pass,
    Fail,
}

public enum FitnessBmiBand
{
    LowWeight,
    Normal,
    Overweight,
    Obese,
}

public sealed class FitnessInput
{
    public FitnessGender? Gender { get; init; }
    public FitnessGradeGroup? GradeGroup { get; init; }
    public double? HeightCm { get; init; }
    public double? WeightKg { get; init; }
    public double? VitalCapacityMl { get; init; }
    public double? Sprint50mSeconds { get; init; }
    public double? SitAndReachCm { get; init; }
    public double? StandingJumpCm { get; init; }
    public double? UpperStrengthCount { get; init; }
    public double? EnduranceRunSeconds { get; init; }
}

public sealed record FitnessItemResult(
    FitnessItem Item,
    double? Value,
    int? Score,
    int Bonus,
    FitnessBmiBand? BmiBand)
{
    public bool IsScored => Score is not null;

    public double? WeightedScore => Score is { } score
        ? score * FitnessStandard.WeightPercent(Item) / 100.0
        : null;
}

public sealed record FitnessResult(
    IReadOnlyList<FitnessItemResult> Items,
    double? StandardScore,
    int BonusScore,
    double? TotalScore,
    FitnessGrade? Grade,
    double? Bmi,
    FitnessBmiBand? BmiBand)
{
    public static readonly FitnessResult Empty = new([], null, 0, null, null, null, null);

    public bool IsComplete => TotalScore is not null;

    public int ScoredItemCount => Items.Count(item => item.IsScored);

    public FitnessItemResult? ResultFor(FitnessItem item) =>
        Items.FirstOrDefault(result => result.Item == item);
}

public static class FitnessLabels
{
    public static string Label(this FitnessGender gender) =>
        gender == FitnessGender.Male ? "男" : "女";

    public static string Label(this FitnessGradeGroup group) =>
        group == FitnessGradeGroup.Lower ? "大一·大二" : "大三·大四";

    public static string Label(this FitnessGradeYear year) => year switch
    {
        FitnessGradeYear.Freshman => "大一",
        FitnessGradeYear.Sophomore => "大二",
        FitnessGradeYear.Junior => "大三",
        _ => "大四",
    };

    public static FitnessGradeGroup Group(this FitnessGradeYear year) =>
        year is FitnessGradeYear.Freshman or FitnessGradeYear.Sophomore
            ? FitnessGradeGroup.Lower
            : FitnessGradeGroup.Upper;

    public static string Label(this FitnessItem item, FitnessGender? gender) => item switch
    {
        FitnessItem.Bmi => "体重指数",
        FitnessItem.VitalCapacity => "肺活量",
        FitnessItem.Sprint50m => "50 米跑",
        FitnessItem.SitAndReach => "坐位体前屈",
        FitnessItem.StandingJump => "立定跳远",
        FitnessItem.UpperStrength => gender == FitnessGender.Female ? "一分钟仰卧起坐" : "引体向上",
        FitnessItem.EnduranceRun => gender == FitnessGender.Female ? "800 米跑" : "1000 米跑",
        _ => item.ToString(),
    };

    public static string? Unit(this FitnessItem item) => item switch
    {
        FitnessItem.Bmi => null,
        FitnessItem.VitalCapacity => "ml",
        FitnessItem.Sprint50m => "秒",
        FitnessItem.SitAndReach => "厘米",
        FitnessItem.StandingJump => "厘米",
        FitnessItem.UpperStrength => "次",
        FitnessItem.EnduranceRun => "分 秒",
        _ => null,
    };

    public static string Label(this FitnessGrade grade) => grade switch
    {
        FitnessGrade.Excellent => "优秀",
        FitnessGrade.Good => "良好",
        FitnessGrade.Pass => "及格",
        _ => "不及格",
    };

    public static FitnessGrade? Next(this FitnessGrade grade) => grade switch
    {
        FitnessGrade.Fail => FitnessGrade.Pass,
        FitnessGrade.Pass => FitnessGrade.Good,
        FitnessGrade.Good => FitnessGrade.Excellent,
        _ => null,
    };

    public static double MinimumScore(this FitnessGrade grade) => grade switch
    {
        FitnessGrade.Excellent => 90,
        FitnessGrade.Good => 80,
        FitnessGrade.Pass => 60,
        _ => 0,
    };

    public static string Label(this FitnessBmiBand band) => band switch
    {
        FitnessBmiBand.LowWeight => "低体重",
        FitnessBmiBand.Normal => "正常",
        FitnessBmiBand.Overweight => "超重",
        _ => "肥胖",
    };
}
