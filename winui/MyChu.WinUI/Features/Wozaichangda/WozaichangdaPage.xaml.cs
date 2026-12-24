using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Pages;

namespace MyChu_WinUI.Features.Wozaichangda;

/// <summary>Port of wozaichangda_page.dart: category list → open app in authenticated WebView.</summary>
public sealed partial class WozaichangdaPage : Page
{
    private readonly WozaichangdaService _service = new();
    private IReadOnlyList<WozaichangdaCategory>? _categories;
    private bool _loading;
    private int _generation;

    public WozaichangdaPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        var generation = ++_generation;
        _loading = true;
        StatusText.Text = "正在加载…";
        Host.Children.Clear();
        try
        {
            var categories = await _service.FetchAppsAsync(HiddenWebView, CancellationToken.None);
            if (generation != _generation) return;
            _categories = categories;
            LoginButton.Visibility = Visibility.Collapsed;
            Render();
        }
        catch (WozaichangdaAuthException)
        {
            if (generation != _generation) return;
            LoginButton.Visibility = Visibility.Visible;
            ShowError("加载失败", "统一身份认证登录状态已失效，请重新登录后重试。");
        }
        catch (Exception error)
        {
            if (generation != _generation) return;
            ShowError("加载失败", error.Message);
        }
        finally { _loading = false; }
    }

    private void ShowError(string title, string detail)
    {
        StatusText.Text = title;
        Host.Children.Clear();
        Host.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        Host.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        var retry = new Button { Content = "重试" };
        retry.Click += (_, _) => _ = LoadAsync();
        Host.Children.Add(retry);
    }

    private void Render()
    {
        Host.Children.Clear();
        if (_categories is null || _categories.Count == 0)
        {
            StatusText.Text = "暂无应用";
            Host.Children.Add(new TextBlock { Text = "暂无应用", Opacity = 0.7 });
            return;
        }
        StatusText.Text = "学工服务与常用事务";
        foreach (var category in _categories)
        {
            if (category.Name.Length > 0)
            {
                Host.Children.Add(new TextBlock
                {
                    Text = category.Name,
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
                    Margin = new Thickness(4, 8, 0, 0),
                });
            }
            foreach (var app in category.Apps)
            {
                Host.Children.Add(CreateAppTile(app));
            }
        }
    }

    private FrameworkElement CreateAppTile(WozaichangdaApp app)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement icon;
        if (Uri.TryCreate(app.Icon, UriKind.Absolute, out var iconUri) &&
            (iconUri.Scheme == "http" || iconUri.Scheme == "https"))
        {
            icon = new Image
            {
                Width = 40,
                Height = 40,
                Source = new BitmapImage(iconUri),
                Stretch = Stretch.UniformToFill,
            };
        }
        else
        {
            icon = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x33, 0x60, 0xCD, 0xCA)),
                Child = new FontIcon { Glyph = "\uE71D", FontSize = 18 },
            };
        }
        grid.Children.Add(icon);
        var name = new TextBlock
        {
            Text = app.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = Microsoft.UI.Text.FontWeights.Medium,
        };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        var chevron = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 12,
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        var tile = new Button
        {
            Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Brush,
            BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = grid,
        };
        AutomationProperties.SetName(tile, app.Name);
        tile.Click += (_, _) =>
        {
            var uri = WozaichangdaService.ResolveAppUri(app);
            if (uri is null) return;
            // The shared WebView2 profile already holds the CAS session; the
            // WebPage host reuses it.
            Frame.Navigate(typeof(WebPage), new WebTarget(app.Name, uri.ToString()));
        };
        return tile;
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadAsync();
    }

    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        var core = await Services.CampusWebViewBootstrap.EnsureAsync(HiddenWebView);
        await Services.CampusWebViewBootstrap.RecoverIdentitySessionAsync(core);
        await LoadAsync();
    }
}

public sealed record WebTarget(string Title, string Url);
