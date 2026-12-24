using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Features.FriendSchedule;
using MyChu_WinUI.Services;
using Windows.UI;

namespace MyChu_WinUI.Pages;

public sealed record FriendScheduleViewContext(string FriendName, string SnapshotId);

/// <summary>好友课表查看（只读网格，日历与节次取自好友文档本身）。</summary>
public sealed partial class FriendScheduleViewPage : Page
{
    private static readonly uint[] Palette =
    [
        0xFF2F4F6F, 0xFF3B5B4B, 0xFF5B4A33, 0xFF4A3B5C,
        0xFF3F4A2E, 0xFF5C3A3A, 0xFF2E4E4E, 0xFF3D3D63,
    ];

    private readonly FriendScheduleStore _store = new();
    private FriendScheduleDocument? _document;
    private int _selectedWeek;
    private bool _suppress;

    public FriendScheduleViewPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not FriendScheduleViewContext context) return;
        TitleText.Text = context.FriendName;
        _document = await _store.ReadSnapshotAsync(context.SnapshotId);
        if (_document is null)
        {
            SubtitleText.Text = "课表快照不可用";
            return;
        }
        SubtitleText.Text =
            $"{_document.SemesterLabel} · {_document.CourseCount} 门课 · 导出 {FriendScheduleFormat.FormatDisplayTime(_document.ExportedAt)}";
        var today = DateOnly.FromDateTime(East8Time.NowWall);
        _selectedWeek = _document.Calendar.WeekForDate(today) ?? 0;
        var items = new List<string> { "全部" };
        items.AddRange(Enumerable.Range(1, _document.Calendar.MaxWeek).Select(week => $"第 {week} 周"));
        _suppress = true;
        WeekPicker.ItemsSource = items;
        WeekPicker.SelectedIndex = _selectedWeek;
        _suppress = false;
        Render();
    }

    private void WeekPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || WeekPicker.SelectedIndex < 0) return;
        _selectedWeek = WeekPicker.SelectedIndex;
        Render();
    }

    private void Render()
    {
        if (_document is null) return;
        var calendar = _document.Calendar;
        var maxPeriod = Math.Max(1, calendar.PeriodCount);
        TimetableGrid.Children.Clear();
        TimetableGrid.ColumnDefinitions.Clear();
        TimetableGrid.RowDefinitions.Clear();
        TimetableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        for (var day = 1; day <= 7; day++)
        {
            TimetableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        TimetableGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        for (var period = 1; period <= maxPeriod; period++)
        {
            TimetableGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
        }

        AddCell(0, 0, "节次", centered: true);
        string[] dayNames = ["周一", "周二", "周三", "周四", "周五", "周六", "周日"];
        for (var day = 1; day <= 7; day++)
        {
            var text = dayNames[day - 1];
            if (_selectedWeek > 0)
            {
                var date = calendar.WeekStart(_selectedWeek).AddDays(day - 1);
                text += $"\n{date.Month}/{date.Day}";
            }
            AddCell(day, 0, text, centered: true, bold: true);
        }
        for (var period = 1; period <= maxPeriod; period++)
        {
            var info = calendar.Period(period);
            AddCell(0, period, $"第 {period} 节\n{info?.StartText}–{info?.EndText}", centered: true, small: true);
        }

        foreach (var course in _document.Courses)
        {
            if (course.Weekday is < 1 or > 7) continue;
            if (course.StartPeriod < 1 || course.EndPeriod > maxPeriod ||
                course.EndPeriod < course.StartPeriod) continue;
            if (_selectedWeek > 0 && !course.OccursInWeek(_selectedWeek)) continue;
            var span = course.EndPeriod - course.StartPeriod + 1;
            var panel = new StackPanel { Spacing = 1 };
            panel.Children.Add(new TextBlock
            {
                Text = course.Name,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                FontWeight = FontWeights.SemiBold,
                FontSize = span >= 2 ? 12 : 11,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 3,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (course.Location.Length > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = course.Location,
                    Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                    FontSize = 10,
                    Opacity = 0.75,
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            if (span >= 2 && course.Teacher.Length > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = course.Teacher,
                    Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                    FontSize = 10,
                    Opacity = 0.65,
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            var block = new Border
            {
                Background = new SolidColorBrush(ColorFor(course.Name)),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(3, 3, 3, 3),
                Child = panel,
            };
            ToolTipService.SetToolTip(block,
                $"{course.Name}\n{dayNames[course.Weekday - 1]} · 第 {course.StartPeriod}-{course.EndPeriod} 节\n{course.Teacher} {course.Location}".Trim());
            Grid.SetColumn(block, course.Weekday);
            Grid.SetRow(block, course.StartPeriod);
            Grid.SetRowSpan(block, span);
            TimetableGrid.Children.Add(block);
        }
    }

    private void AddCell(int column, int row, string text, bool centered = false, bool bold = false, bool small = false)
    {
        var cell = new TextBlock
        {
            Text = text,
            FontSize = small ? 11 : 12,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left,
            TextWrapping = TextWrapping.Wrap,
            Opacity = small ? 0.70 : 0.90,
        };
        Grid.SetColumn(cell, column);
        Grid.SetRow(cell, row);
        TimetableGrid.Children.Add(cell);
    }

    private static Color ColorFor(string name)
    {
        var hash = 0;
        foreach (var character in name) hash = unchecked(hash * 31 + character) & 0x7fffffff;
        var value = Palette[hash % Palette.Length];
        return Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }
}
