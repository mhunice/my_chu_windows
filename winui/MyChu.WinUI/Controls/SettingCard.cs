using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MyChu_WinUI.Controls;

/// <summary>WinUI 设置卡片风格的可点击行：图标 + 标题/说明 + 右侧状态或箭头。</summary>
public static class SettingCard
{
    public static Brush? Resource(string key) => Application.Current.Resources[key] as Brush;

    public static Button Create(string glyph, string title, string description, string? status, Action onClick)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 20,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        grid.Children.Add(icon);

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (description.Length > 0)
        {
            text.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (!string.IsNullOrEmpty(status))
        {
            right.Children.Add(new TextBlock
            {
                Text = status,
                FontSize = 12,
                Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        right.Children.Add(new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 12,
            Style = (Style)Application.Current.Resources["SettingCardSecondaryIconStyle"],
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(16, 10, 16, 10),
            Style = (Style)Application.Current.Resources["SettingCardButtonStyle"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => onClick();
        return button;
    }
}
