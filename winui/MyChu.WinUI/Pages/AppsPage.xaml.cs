using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Controls;
using MyChu_WinUI.Data;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

public sealed partial class AppsPage : Page
{
    private static readonly string[] CategoryOrder =
        ["learning", "academic", "campus", "life", "development", "other"];

    private const double MinCardWidth = 340;
    private const double HorizontalPadding = 72;
    private const double RailWidth = 200;
    private const double RailGap = 20;
    private const double WideThreshold = 1200;

    private readonly Dictionary<string, FrameworkElement> _sections = new(StringComparer.Ordinal);
    private readonly List<(string Category, string Text)> _railItems = [];
    private int _columns = 2;
    private bool _railVisible;

    public AppsPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Render(SearchBox.Text);
    }

    private void ApplyLayout(double width)
    {
        var available = Math.Max(0, width - HorizontalPadding);
        SearchBox.Width = Math.Min(480, available);
        var showRail = available >= WideThreshold;
        var contentWidth = showRail ? available - RailWidth - RailGap : available;
        var columns = Math.Max(1, (int)Math.Floor(contentWidth / MinCardWidth));

        if (showRail != _railVisible)
        {
            _railVisible = showRail;
            RailColumn.Width = new GridLength(showRail ? RailWidth : 0);
            RailScroll.Visibility = showRail ? Visibility.Visible : Visibility.Collapsed;
        }
        if (columns != _columns)
        {
            _columns = columns;
            Render(SearchBox.Text);
        }
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        Render(sender.Text);
    }

    private void Render(string? query)
    {
        var q = (query ?? string.Empty).Trim();
        SectionsHost.Children.Clear();
        _sections.Clear();
        _railItems.Clear();
        foreach (var category in CategoryOrder)
        {
            var apps = AppCatalog.All
                .Where(entry => entry.Category == category)
                .Where(entry => q.Length == 0 ||
                                entry.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                entry.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (apps.Count == 0) continue;
            var label = AppCatalog.CategoryLabel(category);
            var section = CreateSection(label, apps);
            _sections[category] = section;
            _railItems.Add((category, $"{label} · {apps.Count}"));
            SectionsHost.Children.Add(section);
        }
        BuildRail();
    }

    private FrameworkElement CreateSection(string label, List<AppEntry> apps)
    {
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 4 };
        var columns = Math.Max(1, _columns);
        for (var column = 0; column < columns; column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = (apps.Count + columns - 1) / columns;
        for (var row = 0; row < rows; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var index = 0; index < apps.Count; index++)
        {
            var app = apps[index];
            var card = SettingCard.Create(
                AppGlyphs.For(app), app.Name, app.Description, app.Status == "原生" ? null : app.Status,
                () => _ = AppLauncher.LaunchAsync(Frame, XamlRoot, app));
            Grid.SetRow(card, index / columns);
            Grid.SetColumn(card, index % columns);
            grid.Children.Add(card);
        }
        var section = new StackPanel { Spacing = 8 };
        section.Children.Add(new TextBlock
        {
            Text = $"{label} · {apps.Count}",
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            Foreground = SettingCard.Resource("TextFillColorSecondaryBrush"),
            Margin = new Thickness(4, 0, 0, 0),
        });
        section.Children.Add(grid);
        return section;
    }

    private void BuildRail()
    {
        RailHost.Children.Clear();
        foreach (var (category, text) in _railItems)
        {
            var target = category;
            var button = new Button
            {
                Content = text,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 8, 10, 8),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
            };
            button.Click += (_, _) => ScrollToSection(target);
            RailHost.Children.Add(button);
        }
    }

    private void ScrollToSection(string category)
    {
        if (!_sections.TryGetValue(category, out var section)) return;
        try
        {
            var point = section.TransformToVisual(SectionsHost)
                .TransformPoint(new Windows.Foundation.Point(0, 0));
            ContentScroll.ChangeView(null, Math.Max(0, point.Y), null);
        }
        catch
        {
        }
    }
}
