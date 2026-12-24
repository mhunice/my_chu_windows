using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyChu_WinUI.Features.FitnessTest;

public sealed record FitnessItemView(
    string Name,
    string Detail,
    string WeightedText,
    string ScoreText,
    string BonusText);

public sealed partial class FitnessTestPage : Page
{
    private bool _ready;

    public FitnessTestPage()
    {
        InitializeComponent();
        GenderBox.ItemsSource = new[] { "男", "女" };
        GradeBox.ItemsSource = new[] { "大一", "大二", "大三", "大四" };
        GenderBox.SelectedIndex = -1;
        GradeBox.SelectedIndex = -1;
        Loaded += (_, _) =>
        {
            _ready = true;
            Recalculate();
        };
    }

    private void MainGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 900;
        if (compact)
        {
            MainGrid.ColumnDefinitions[1].Width = new GridLength(0);
            Grid.SetRow(InputCard, 0);
            Grid.SetColumn(InputCard, 0);
            Grid.SetColumnSpan(InputCard, 2);
            Grid.SetRow(ResultCard, 1);
            Grid.SetColumn(ResultCard, 0);
            Grid.SetColumnSpan(ResultCard, 2);
        }
        else
        {
            MainGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(InputCard, 0);
            Grid.SetColumn(InputCard, 0);
            Grid.SetColumnSpan(InputCard, 1);
            Grid.SetRow(ResultCard, 0);
            Grid.SetColumn(ResultCard, 1);
            Grid.SetColumnSpan(ResultCard, 1);
        }
    }

    private void Identity_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateItemLabels();
        Recalculate();
    }

    private void Input_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready) return;
        Recalculate();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        _ready = false;
        try
        {
            GenderBox.SelectedIndex = -1;
            GradeBox.SelectedIndex = -1;
            foreach (var box in new[]
                     {
                         HeightBox, WeightBox, VitalCapacityBox, SprintBox,
                         SitAndReachBox, StandingJumpBox, UpperStrengthBox,
                         EnduranceMinutesBox, EnduranceSecondsBox,
                     })
            {
                box.Value = double.NaN;
            }
        }
        finally
        {
            _ready = true;
        }
        UpdateItemLabels();
        Recalculate();
    }

    private void UpdateItemLabels()
    {
        var gender = SelectedGender();
        UpperStrengthLabel.Text = gender switch
        {
            FitnessGender.Female => "一分钟仰卧起坐（次）",
            FitnessGender.Male => "引体向上（次）",
            _ => "引体向上 / 仰卧起坐（次）",
        };
        EnduranceLabel.Text = gender switch
        {
            FitnessGender.Female => "800 米跑（分 秒）",
            FitnessGender.Male => "1000 米跑（分 秒）",
            _ => "1000 米 / 800 米（分 秒）",
        };
    }

    private FitnessGender? SelectedGender() => GenderBox.SelectedIndex switch
    {
        0 => FitnessGender.Male,
        1 => FitnessGender.Female,
        _ => null,
    };

    private FitnessGradeGroup? SelectedGradeGroup()
    {
        var year = GradeBox.SelectedIndex switch
        {
            0 => FitnessGradeYear.Freshman,
            1 => FitnessGradeYear.Sophomore,
            2 => FitnessGradeYear.Junior,
            3 => FitnessGradeYear.Senior,
            _ => (FitnessGradeYear?)null,
        };
        return year?.Group();
    }

    private void Recalculate()
    {
        var gender = SelectedGender();
        var gradeGroup = SelectedGradeGroup();
        var input = new FitnessInput
        {
            Gender = gender,
            GradeGroup = gradeGroup,
            HeightCm = ReadBox(HeightBox),
            WeightKg = ReadBox(WeightBox),
            VitalCapacityMl = RoundOrNull(ReadBox(VitalCapacityBox)),
            Sprint50mSeconds = ReadBox(SprintBox),
            SitAndReachCm = ReadBox(SitAndReachBox),
            StandingJumpCm = ReadBox(StandingJumpBox),
            UpperStrengthCount = RoundOrNull(ReadBox(UpperStrengthBox)),
            EnduranceRunSeconds = ReadEndurance(),
        };
        var result = FitnessStandard.Evaluate(input);
        Render(result, gender, gradeGroup);
    }

    private static double? ReadBox(NumberBox box)
    {
        var value = box.Value;
        return double.IsNaN(value) || double.IsInfinity(value) ? null : value;
    }

    private static double? RoundOrNull(double? value) =>
        value is { } number ? Math.Round(number, MidpointRounding.AwayFromZero) : null;

    private double? ReadEndurance()
    {
        var minutes = ReadBox(EnduranceMinutesBox);
        var seconds = ReadBox(EnduranceSecondsBox);
        if (minutes is null && seconds is null) return null;
        var total = (minutes ?? 0) * 60 + (seconds ?? 0);
        return total > 0 ? total : null;
    }

    private void Render(
        FitnessResult result,
        FitnessGender? gender,
        FitnessGradeGroup? gradeGroup)
    {
        TotalScoreText.Text = result.TotalScore is { } total
            ? total.ToString("0.0")
            : "—";
        GradeText.Text = result.Grade?.Label() ??
                         (result.IsComplete ? "—" : "请补全信息");
        if (result.TotalScore is { } totalScore && result.Grade is { } grade)
        {
            var next = grade.Next();
            NextGradeText.Text = next is { } nextGrade
                ? $"距 {nextGrade.Label()} 还差 {Math.Max(0, nextGrade.MinimumScore() - totalScore):0.0} 分"
                : "已达到最高等级。";
        }
        else
        {
            var missing = 7 - result.ScoredItemCount;
            NextGradeText.Text = missing > 0
                ? $"还有 {missing} 项没有可计算的成绩。"
                : "补全各项成绩后显示等级与下一等级差距。";
        }

        StandardBonusText.Text = result.StandardScore is { } standard
            ? $"{standard:0.0} / +{result.BonusScore}"
            : "—";
        BmiText.Text = result.Bmi is { } bmi
            ? $"{bmi:0.0} · {result.BmiBand?.Label() ?? "待选性别"}"
            : "—";

        var views = new List<FitnessItemView>();
        foreach (var item in result.Items)
        {
            var unit = item.Item.Unit();
            var detail = item.Value switch
            {
                null => "未填写",
                _ when item.Item == FitnessItem.Bmi =>
                    $"{item.Value:0.0} · {item.BmiBand?.Label() ?? "待选性别"}",
                _ when item.Item == FitnessItem.EnduranceRun =>
                    FormatSeconds(item.Value!.Value),
                _ when item.Item == FitnessItem.UpperStrength =>
                    $"{item.Value:0} 次",
                _ => $"{item.Value:0.##} {unit}",
            };
            views.Add(new FitnessItemView(
                item.Item.Label(gender),
                detail,
                item.WeightedScore is { } weighted ? $"{weighted:0.0}" : "—",
                item.Score?.ToString() ?? "—",
                item.Bonus > 0 ? $"+{item.Bonus}" : string.Empty));
        }
        ItemsHost.ItemsSource = views;
    }

    private static string FormatSeconds(double seconds)
    {
        var total = (int)Math.Round(seconds, MidpointRounding.AwayFromZero);
        return total < 60
            ? $"{total} 秒"
            : $"{total / 60} 分 {total % 60} 秒";
    }
}
