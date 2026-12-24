using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyChu_WinUI.Controls;

/// <summary>
/// 等宽自适应卡片面板：按可用宽度把子项排成多列（最小列宽 <see cref="MinItemWidth"/>）。
/// 文本块（空状态/提示）独占整行。
/// </summary>
public sealed class AdaptiveCardPanel : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(AdaptiveCardPanel),
        new PropertyMetadata(380d, OnLayoutChanged));

    public static readonly DependencyProperty ColumnSpacingProperty = DependencyProperty.Register(
        nameof(ColumnSpacing), typeof(double), typeof(AdaptiveCardPanel),
        new PropertyMetadata(8d, OnLayoutChanged));

    public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(
        nameof(RowSpacing), typeof(double), typeof(AdaptiveCardPanel),
        new PropertyMetadata(8d, OnLayoutChanged));

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((AdaptiveCardPanel)d).InvalidateMeasure();
    }

    private int ColumnsFor(double width)
    {
        var min = Math.Max(1, MinItemWidth);
        var spacing = Math.Max(0, ColumnSpacing);
        return Math.Max(1, (int)Math.Floor((width + spacing) / (min + spacing)));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Math.Max(1, MinItemWidth) : Math.Max(0, availableSize.Width);
        var columns = ColumnsFor(width);
        var spacing = Math.Max(0, ColumnSpacing);
        var rowSpacing = Math.Max(0, RowSpacing);
        var itemWidth = columns > 1 ? (width - spacing * (columns - 1)) / columns : width;
        if (itemWidth <= 0) itemWidth = Math.Max(1, width);

        double total = 0;
        double rowHeight = 0;
        var used = 0;
        foreach (var child in Children)
        {
            if (child is TextBlock)
            {
                if (used > 0)
                {
                    total += rowHeight + rowSpacing;
                    used = 0;
                    rowHeight = 0;
                }
                child.Measure(new Size(width, double.PositiveInfinity));
                total += child.DesiredSize.Height + rowSpacing;
                continue;
            }
            child.Measure(new Size(itemWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            used++;
            if (used == columns)
            {
                total += rowHeight + rowSpacing;
                used = 0;
                rowHeight = 0;
            }
        }
        if (used > 0) total += rowHeight + rowSpacing;
        if (total > 0) total -= rowSpacing;
        return new Size(width, Math.Max(0, total));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Max(0, finalSize.Width);
        var columns = ColumnsFor(width);
        var spacing = Math.Max(0, ColumnSpacing);
        var rowSpacing = Math.Max(0, RowSpacing);
        var itemWidth = columns > 1 ? (width - spacing * (columns - 1)) / columns : width;
        if (itemWidth <= 0) itemWidth = Math.Max(1, width);

        double y = 0;
        double rowHeight = 0;
        var used = 0;
        foreach (var child in Children)
        {
            if (child is TextBlock)
            {
                if (used > 0)
                {
                    y += rowHeight + rowSpacing;
                    used = 0;
                    rowHeight = 0;
                }
                child.Arrange(new Rect(0, y, width, child.DesiredSize.Height));
                y += child.DesiredSize.Height + rowSpacing;
                continue;
            }
            var x = used * (itemWidth + spacing);
            child.Arrange(new Rect(x, y, itemWidth, child.DesiredSize.Height));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            used++;
            if (used == columns)
            {
                y += rowHeight + rowSpacing;
                used = 0;
                rowHeight = 0;
            }
        }
        return finalSize;
    }
}
