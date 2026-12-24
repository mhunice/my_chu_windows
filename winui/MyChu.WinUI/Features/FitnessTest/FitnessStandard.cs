namespace MyChu_WinUI.Features.FitnessTest;

/// <summary>
/// Port of 《国家学生体质健康标准（2014 年修订）》大学阶段评分逻辑.
/// The 12 scoring tables are generated in FitnessTables.g.cs.
/// </summary>
public static class FitnessStandard
{
    public const double MaximumStandardScore = 100;
    public const int MaximumBonusScore = 20;
    public const double MaximumTotalScore = 120;
    public const int MaximumItemBonus = 10;

    private static readonly int[] Run1000BonusSteps = [4, 8, 12, 16, 20, 23, 26, 29, 32, 35];
    private static readonly int[] SitUpBonusSteps = [2, 4, 6, 7, 8, 9, 10, 11, 12, 13];
    private static readonly int[] Run800BonusSteps = [5, 10, 15, 20, 25, 30, 35, 40, 45, 50];

    public static int WeightPercent(FitnessItem item) => item switch
    {
        FitnessItem.Bmi => 15,
        FitnessItem.VitalCapacity => 15,
        FitnessItem.Sprint50m => 20,
        FitnessItem.SitAndReach => 10,
        FitnessItem.StandingJump => 10,
        FitnessItem.UpperStrength => 10,
        FitnessItem.EnduranceRun => 20,
        _ => 0,
    };

    public static bool IsBonusItem(FitnessItem item) =>
        item is FitnessItem.UpperStrength or FitnessItem.EnduranceRun;

    public static bool IsLowerValueBetter(FitnessItem item) =>
        item is FitnessItem.Sprint50m or FitnessItem.EnduranceRun;

    public static double BmiFor(double heightCm, double weightKg)
    {
        var meters = heightCm / 100.0;
        return RoundToOneTenth(weightKg / (meters * meters));
    }

    public static FitnessBmiBand BmiBandFor(double bmi, FitnessGender gender)
    {
        var lowWeightCeiling = gender == FitnessGender.Male ? 17.8 : 17.1;
        if (bmi <= lowWeightCeiling) return FitnessBmiBand.LowWeight;
        if (bmi <= 23.9) return FitnessBmiBand.Normal;
        if (bmi <= 27.9) return FitnessBmiBand.Overweight;
        return FitnessBmiBand.Obese;
    }

    public static int BmiScoreFor(FitnessBmiBand band) => band switch
    {
        FitnessBmiBand.Normal => 100,
        FitnessBmiBand.LowWeight or FitnessBmiBand.Overweight => 80,
        FitnessBmiBand.Obese => 60,
        _ => 0,
    };

    public static FitnessResult Evaluate(FitnessInput input)
    {
        var gender = input.Gender;
        var gradeGroup = input.GradeGroup;
        var heightCm = input.HeightCm;
        var weightKg = input.WeightKg;

        var hasBodyMetrics =
            heightCm is > 0 && weightKg is > 0;
        var bmi = hasBodyMetrics
            ? BmiFor(heightCm!.Value, weightKg!.Value)
            : (double?)null;
        FitnessBmiBand? band = bmi is { } bmiValue && gender is { } bmiGender
            ? BmiBandFor(bmiValue, bmiGender)
            : null;

        var items = new List<FitnessItemResult>
        {
            new(FitnessItem.Bmi, bmi, band is { } bmiBand ? BmiScoreFor(bmiBand) : (int?)null, 0, band),
            ScoreItem(FitnessItem.VitalCapacity, input.VitalCapacityMl, gender, gradeGroup),
            ScoreItem(FitnessItem.Sprint50m, input.Sprint50mSeconds, gender, gradeGroup),
            ScoreItem(FitnessItem.SitAndReach, input.SitAndReachCm, gender, gradeGroup),
            ScoreItem(FitnessItem.StandingJump, input.StandingJumpCm, gender, gradeGroup),
            ScoreItem(FitnessItem.UpperStrength, input.UpperStrengthCount, gender, gradeGroup),
            ScoreItem(FitnessItem.EnduranceRun, input.EnduranceRunSeconds, gender, gradeGroup),
        };

        var rawStandard = 0.0;
        var bonus = 0;
        var scoredCount = 0;
        foreach (var item in items)
        {
            if (item.WeightedScore is { } weighted)
            {
                scoredCount++;
                rawStandard += weighted;
            }
            bonus += item.Bonus;
        }

        var isComplete = scoredCount == items.Count;
        var standardScore = isComplete
            ? Math.Clamp(RoundToOneTenth(rawStandard), 0, MaximumStandardScore)
            : (double?)null;
        var totalScore = standardScore is { } standard
            ? RoundToOneTenth(standard + (isComplete ? bonus : 0))
            : (double?)null;
        var bonusScore = isComplete
            ? Math.Clamp(bonus, 0, MaximumBonusScore)
            : 0;
        var grade = totalScore is { } total
            ? GradeForScore(total)
            : (FitnessGrade?)null;

        return new FitnessResult(
            items,
            standardScore,
            bonusScore,
            totalScore,
            grade,
            bmi,
            band);
    }

    public static int ScoreFor(
        FitnessItem item,
        double value,
        FitnessGender gender,
        FitnessGradeGroup gradeGroup)
    {
        var rows = RowsFor(item, gender);
        foreach (var row in rows)
        {
            var threshold = gradeGroup == FitnessGradeGroup.Lower
                ? row.LowerGrade
                : row.UpperGrade;
            var reached = IsLowerValueBetter(item)
                ? value <= threshold
                : value >= threshold;
            if (reached) return row.Score;
        }
        return 0;
    }

    public static int BonusFor(
        FitnessItem item,
        double value,
        FitnessGender gender,
        FitnessGradeGroup gradeGroup)
    {
        if (!IsBonusItem(item)) return 0;
        var achieved = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        var isMale = gender == FitnessGender.Male;

        if (item == FitnessItem.UpperStrength)
        {
            if (isMale)
            {
                var extra = achieved - PullUpStandardCount(gradeGroup);
                if (extra <= 0) return 0;
                return Math.Min(extra, MaximumItemBonus);
            }

            var sitUpExtra = achieved - SitUpStandardCount(gradeGroup);
            return StepBonus(sitUpExtra, SitUpBonusSteps);
        }

        var standardSeconds = isMale
            ? Run1000StandardSeconds(gradeGroup)
            : Run800StandardSeconds(gradeGroup);
        var savedSeconds = standardSeconds - achieved;
        return StepBonus(savedSeconds, isMale ? Run1000BonusSteps : Run800BonusSteps);
    }

    private static FitnessItemResult ScoreItem(
        FitnessItem item,
        double? value,
        FitnessGender? gender,
        FitnessGradeGroup? gradeGroup)
    {
        if (value is null) return new FitnessItemResult(item, null, null, 0, null);
        if (gender is null || gradeGroup is null)
        {
            return new FitnessItemResult(item, value, null, 0, null);
        }
        return new FitnessItemResult(
            item,
            value,
            ScoreFor(item, value.Value, gender.Value, gradeGroup.Value),
            BonusFor(item, value.Value, gender.Value, gradeGroup.Value),
            null);
    }

    private static FitnessScoreRow[] RowsFor(FitnessItem item, FitnessGender gender) => item switch
    {
        FitnessItem.VitalCapacity => gender == FitnessGender.Male
            ? FitnessTables.MaleVitalCapacity
            : FitnessTables.FemaleVitalCapacity,
        FitnessItem.Sprint50m => gender == FitnessGender.Male
            ? FitnessTables.MaleSprint50m
            : FitnessTables.FemaleSprint50m,
        FitnessItem.SitAndReach => gender == FitnessGender.Male
            ? FitnessTables.MaleSitAndReach
            : FitnessTables.FemaleSitAndReach,
        FitnessItem.StandingJump => gender == FitnessGender.Male
            ? FitnessTables.MaleStandingJump
            : FitnessTables.FemaleStandingJump,
        FitnessItem.UpperStrength => gender == FitnessGender.Male
            ? FitnessTables.MaleUpperStrength
            : FitnessTables.FemaleUpperStrength,
        FitnessItem.EnduranceRun => gender == FitnessGender.Male
            ? FitnessTables.MaleEnduranceRun
            : FitnessTables.FemaleEnduranceRun,
        _ => [],
    };

    private static int StepBonus(int extra, int[] steps)
    {
        if (extra <= 0) return 0;
        var bonus = 0;
        for (var index = 0; index < steps.Length; index++)
        {
            if (extra < steps[index]) break;
            bonus = index + 1;
        }
        return bonus;
    }

    private static int PullUpStandardCount(FitnessGradeGroup group) =>
        group == FitnessGradeGroup.Lower ? 19 : 20;

    private static int SitUpStandardCount(FitnessGradeGroup group) =>
        group == FitnessGradeGroup.Lower ? 56 : 57;

    private static int Run1000StandardSeconds(FitnessGradeGroup group) =>
        group == FitnessGradeGroup.Lower ? 197 : 195;

    private static int Run800StandardSeconds(FitnessGradeGroup group) =>
        group == FitnessGradeGroup.Lower ? 198 : 196;

    private static double RoundToOneTenth(double value) =>
        Math.Round(value, 1, MidpointRounding.AwayFromZero);

    private static FitnessGrade GradeForScore(double score)
    {
        if (score >= 90) return FitnessGrade.Excellent;
        if (score >= 80) return FitnessGrade.Good;
        if (score >= 60) return FitnessGrade.Pass;
        return FitnessGrade.Fail;
    }
}
