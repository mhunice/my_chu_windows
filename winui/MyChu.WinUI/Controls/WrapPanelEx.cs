using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyChu_WinUI.Controls;

/// <summary>横向自动换行的行面板：宽度不够时把子项折到下一行（用于表单行/工具行）。</summary>
public sealed class WrapPanelEx : Panel
{
    public static readonly DependencyProperty HorizontalSpacingProperty = DependencyProperty.Register(
        nameof(HorizontalSpacing), typeof(double), typeof(WrapPanelEx),
        new PropertyMetadata(8d, OnLayoutChanged));

    public static readonly DependencyProperty VerticalSpacingProperty = DependencyProperty.Register(
        nameof(VerticalSpacing), typeof(double), typeof(WrapPanelEx),
        new PropertyMetadata(8d, OnLayoutChanged));

    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    private static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((WrapPanelEx)d).InvalidateMeasure();

    private double MeasureWidth(Size availableSize)
    {
        return double.IsInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var hSpacing = Math.Max(0, HorizontalSpacing);
        var vSpacing = Math.Max(0, VerticalSpacing);
        var width = MeasureWidth(availableSize);
        double x = 0, y = 0, rowHeight = 0, maxX = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var childWidth = Math.Min(child.DesiredSize.Width, width);
            if (x > 0 && x + childWidth > width)
            {
                y += rowHeight + vSpacing;
                x = 0;
                rowHeight = 0;
            }
            x += childWidth + hSpacing;
            maxX = Math.Max(maxX, x - hSpacing);
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
        }
        var height = Children.Count == 0 ? 0 : y + rowHeight;
        var measuredWidth = double.IsInfinity(availableSize.Width) ? Math.Max(0, maxX) : width;
        return new Size(measuredWidth, Math.Max(0, height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var hSpacing = Math.Max(0, HorizontalSpacing);
        var vSpacing = Math.Max(0, VerticalSpacing);
        var width = Math.Max(0, finalSize.Width);
        var rows = new List<List<(UIElement Child, double X, double Width)>>();
        var current = new List<(UIElement Child, double X, double Width)>();
        double x = 0;
        foreach (var child in Children)
        {
            var childWidth = Math.Min(child.DesiredSize.Width, width);
            if (x > 0 && x + childWidth > width)
            {
                rows.Add(current);
                current = [];
                x = 0;
            }
            current.Add((child, x, childWidth));
            x += childWidth + hSpacing;
        }
        if (current.Count > 0) rows.Add(current);

        double y = 0;
        foreach (var row in rows)
        {
            var rowHeight = row.Max(item => item.Child.DesiredSize.Height);
            foreach (var (child, colX, childWidth) in row)
                child.Arrange(new Rect(colX, y, childWidth, rowHeight));
            y += rowHeight + vSpacing;
        }
        return finalSize;
    }
}
