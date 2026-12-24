using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace MyChu_WinUI.Features.DormElectricity;

/// <summary>
/// Native grouped vertical bars, ported from dorm_electricity_usage_chart.dart.
/// Presentation only: no network, storage, period fetching, or inferred zeroes.
/// Year data is already monthly aggregated by the caller, dated on each month's first day.
/// </summary>
public sealed partial class ElectricityUsageChart : UserControl
{
    private const double Left = 42;
    private const double ChartHeight = 180;
    private ElectricityPeriod _period = new(ElectricityScale.Month, DateTime.Today);
    private IReadOnlyList<ElectricityMeter> _meters = Array.Empty<ElectricityMeter>();
    private List<DateTime> _dates = new();
    private readonly List<Dictionary<int, ElectricityDailyUsage>> _rows = new();
    private int _selected;
    private bool _userSelected;
    private bool _cost;
    private bool _ready;
    private uint? _dragPointer;

    public ElectricityUsageChart()
    {
        InitializeComponent();
        // Each chart owns its metric selection even when several controls share a page.
        var group = "ElectricityMetric_" + Guid.NewGuid().ToString("N");
        UsageSelector.GroupName = group;
        CostSelector.GroupName = group;
        _ready = true;
        Loaded += (_, _) => Render();
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Render);
    }

    public void SetData(ElectricityPeriod period, IReadOnlyList<ElectricityMeter> meters,
        IReadOnlyDictionary<string, List<ElectricityDailyUsage>> readings)
    {
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(meters);
        ArgumentNullException.ThrowIfNull(readings);
        if (_period.Key != period.Key) _userSelected = false;
        _period = period;
        _meters = meters.ToArray();
        _dates = period.Dates;
        var indexes = _dates.Select((date, index) => (date, index)).ToDictionary(item => item.date, item => item.index);
        _rows.Clear();
        var latest = 0;
        foreach (var meter in _meters)
        {
            var series = new Dictionary<int, ElectricityDailyUsage>();
            if (readings.TryGetValue(meter.Id, out var days))
            {
                foreach (var day in days)
                {
                    var date = new DateTime(day.Date.Year, day.Date.Month, day.Date.Day, 0, 0, 0, DateTimeKind.Utc);
                    if (!indexes.TryGetValue(date, out var index)) continue;
                    series[index] = day;
                    latest = Math.Max(latest, index);
                }
            }
            _rows.Add(series);
        }
        _selected = _userSelected ? Math.Clamp(_selected, 0, _dates.Count - 1) : latest;
        Render();
    }

    private Brush SeriesBrush(int meter) => (meter % 4) switch
    {
        0 => PrimaryPaint.Background,
        1 => SecondPaint.Background,
        2 => ThirdPaint.Background,
        _ => FourthPaint.Background,
    };

    private string? Value(int meter, int index)
    {
        if (!_rows[meter].TryGetValue(index, out var row)) return null;
        return _cost ? row.Amount : row.Kwh;
    }

    private static double? Numeric(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    private void Render()
    {
        if (!_ready || _dates.Count == 0) return;
        var date = _dates[_selected];
        var year = _period.Scale == ElectricityScale.Year;
        var unit = _cost ? "元" : "度";
        UnitText.Text = unit + (year ? " / 月" : " / 日");
        SelectedDateText.Text = year ? $"{date.Year}年{date.Month}月" : $"{date.Month}月{date.Day}日";
        PreviousReadingButton.IsEnabled = _selected > 0;
        NextReadingButton.IsEnabled = _selected < _dates.Count - 1;
        var previous = year ? "上月读数" : "上一天";
        var next = year ? "下月读数" : "下一天";
        ToolTipService.SetToolTip(PreviousReadingButton, previous);
        ToolTipService.SetToolTip(NextReadingButton, next);
        AutomationProperties.SetName(PreviousReadingButton, previous);
        AutomationProperties.SetName(NextReadingButton, next);
        AutomationProperties.SetName(Plot, _cost ? "费用柱状图" : "用电量柱状图");
        LegendHost.Children.Clear();
        for (var meter = 0; meter < _meters.Count; meter++)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            row.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = SeriesBrush(meter), VerticalAlignment = VerticalAlignment.Center });
            var title = new TextBlock
            {
                Text = _meters[meter].Name ?? _meters[meter].DisplayName,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(title, 1); row.Children.Add(title);
            var value = Value(meter, _selected);
            var text = new TextBlock
            {
                Text = value is null ? "暂无记录" : $"{value} {unit}",
                TextAlignment = TextAlignment.Right,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
            Grid.SetColumn(text, 2); row.Children.Add(text);
            LegendHost.Children.Add(row);
        }
        Draw();
    }

    private void Draw()
    {
        Plot.Children.Clear();
        var width = Plot.ActualWidth;
        if (width <= Left + 8 || _dates.Count == 0) return;
        var series = Enumerable.Range(0, _meters.Count)
            .Select(meter => Enumerable.Range(0, _dates.Count).Select(day => Numeric(Value(meter, day))).ToArray()).ToArray();
        var values = series.SelectMany(row => row).Where(value => value.HasValue).Select(value => value!.Value).ToArray();
        var maximum = values.Length == 0 ? 0 : Math.Max(0, values.Max());
        var minimum = values.Length == 0 ? 0 : Math.Min(0, values.Min());
        var top = maximum == 0 && minimum == 0 ? 1 : maximum;
        var span = top - minimum;
        // Normalize before subtracting: preserve the same mapping without overflowing
        // when finite positive and negative corrections are both near double.MaxValue.
        var magnitude = Math.Max(Math.Abs(top), Math.Abs(minimum));
        var normalizedSpan = top / magnitude - minimum / magnitude;
        var height = ChartHeight - 28;
        var step = (width - Left - 8) / _dates.Count;
        double Y(double value) => 4 + (double.IsFinite(span)
            ? (top - value) / span
            : (top / magnitude - value / magnitude) / normalizedSpan) * (height - 8);
        AddLine(Left + (_selected + .5) * step, 0, Left + (_selected + .5) * step, height, .6);
        var zero = Y(0);
        foreach (var tick in new[] { top, minimum, 0d }.Distinct())
        {
            var axis = Y(tick);
            if (tick != 0 && Math.Abs(axis - zero) < 18) continue;
            AddLine(Left, axis, width - 8, axis);
            AddLabel(AxisLabel(tick), 0, axis - 6);
        }
        if (series.Length > 0)
        {
            var groupWidth = step * .72;
            var barWidth = groupWidth / series.Length;
            for (var meter = 0; meter < series.Length; meter++)
            {
                for (var day = 0; day < _dates.Count; day++)
                {
                    if (series[meter][day] is not { } value) continue;
                    var x = Left + day * step + (step - groupWidth) / 2 + meter * barWidth;
                    var valueY = Y(value);
                    var bar = new Rectangle
                    {
                        Width = Math.Max(.5, barWidth - 1),
                        Height = Math.Max(2, Math.Abs(zero - valueY)),
                        RadiusX = 2, RadiusY = 2,
                        Fill = SeriesBrush(meter),
                        Opacity = day == _selected ? 1 : .75,
                        IsHitTestVisible = false,
                    };
                    Canvas.SetLeft(bar, x);
                    Canvas.SetTop(bar, Math.Min(zero, valueY) - (value == 0 ? 1 : 0));
                    Plot.Children.Add(bar);
                }
            }
        }
        var interval = _dates.Count > 20 ? 7 : _dates.Count > 8 ? 2 : 1;
        for (var day = 0; day < _dates.Count; day += interval)
        {
            var date = _dates[day];
            var label = _period.Scale switch
            {
                ElectricityScale.Week => new[] { "一", "二", "三", "四", "五", "六", "日" }[((int)date.DayOfWeek + 6) % 7],
                ElectricityScale.Year => date.Month.ToString(CultureInfo.InvariantCulture),
                _ => date.Day.ToString(CultureInfo.InvariantCulture),
            };
            AddLabel(label, Left + (day + .5) * step - 4, height + 8);
        }
    }

    private void AddLine(double x1, double y1, double x2, double y2, double opacity = 1) => Plot.Children.Add(new Line
    {
        X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
        Stroke = AxisPaint.Background, StrokeThickness = 1, Opacity = opacity, IsHitTestVisible = false,
    });

    private void AddLabel(string text, double left, double top)
    {
        var label = new TextBlock { Text = text, FontSize = 11, Foreground = LabelPaint.Foreground, IsHitTestVisible = false };
        Canvas.SetLeft(label, left); Canvas.SetTop(label, top); Plot.Children.Add(label);
    }

    private static string AxisLabel(double value)
    {
        if (value == 0) return "0";
        var absolute = Math.Abs(value);
        if (absolute >= 1_000_000) return (value / 1_000_000).ToString("F1", CultureInfo.InvariantCulture) + "M";
        if (absolute >= 1_000) return (value / 1_000).ToString("F1", CultureInfo.InvariantCulture) + "k";
        var decimals = absolute >= 100 ? 0 : absolute >= 10 ? 1 : Math.Clamp((int)Math.Floor(2 - Math.Log10(absolute)), 0, 6);
        return value.ToString("F" + decimals, CultureInfo.InvariantCulture);
    }

    private void SelectAt(double x)
    {
        if (_dates.Count == 0 || Plot.ActualWidth <= Left + 8) return;
        Select(Math.Clamp((int)Math.Floor((x - Left) / (Plot.ActualWidth - Left - 8) * _dates.Count), 0, _dates.Count - 1));
    }

    private void Select(int index) { _selected = index; _userSelected = true; Render(); }
    private void PreviousReading_Click(object sender, RoutedEventArgs e) { if (_selected > 0) Select(_selected - 1); }
    private void NextReading_Click(object sender, RoutedEventArgs e) { if (_selected + 1 < _dates.Count) Select(_selected + 1); }
    private void Metric_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _cost = CostSelector.IsChecked == true;
        Render();
    }
    private void Plot_SizeChanged(object sender, SizeChangedEventArgs e) { if (_ready) Draw(); }
    private void Plot_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Plot);
        if (!point.Properties.IsLeftButtonPressed) return;
        _dragPointer = e.Pointer.PointerId;
        Plot.CapturePointer(e.Pointer);
        SelectAt(point.Position.X);
        e.Handled = true;
    }
    private void Plot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointer != e.Pointer.PointerId) return;
        SelectAt(e.GetCurrentPoint(Plot).Position.X);
        e.Handled = true;
    }
    private void Plot_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointer != e.Pointer.PointerId) return;
        SelectAt(e.GetCurrentPoint(Plot).Position.X);
        _dragPointer = null;
        Plot.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }
    private void Plot_PointerCanceled(object sender, PointerRoutedEventArgs e) { _dragPointer = null; Plot.ReleasePointerCapture(e.Pointer); }
    private void Plot_PointerCaptureLost(object sender, PointerRoutedEventArgs e) { _dragPointer = null; }
}
