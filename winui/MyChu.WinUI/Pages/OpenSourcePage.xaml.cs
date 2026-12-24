using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyChu_WinUI.Data;
using Windows.System;

namespace MyChu_WinUI.Pages;

/// <summary>开源信息（对照 Flutter OpenSourcePage）：开源许可、特别鸣谢、主要依赖与第三方许可证。</summary>
public sealed partial class OpenSourcePage : Page
{
    private OpenSourceCatalog _catalog = new();

    public OpenSourcePage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _catalog = await OpenSourceCatalog.LoadAsync();
        Render();
    }

    private void Render()
    {
        LicenseSummaryText.Text = _catalog.LicenseSummary;

        AcknowledgementsHost.Children.Clear();
        AcknowledgementsHost.Children.Add(Text("本项目开发中受到了 "));
        for (var index = 0; index < _catalog.Acknowledgements.Count; index++)
        {
            if (index > 0) AcknowledgementsHost.Children.Add(Text("、"));
            var link = _catalog.Acknowledgements[index];
            var button = new HyperlinkButton
            {
                Content = link.Title,
                Padding = new Thickness(0),
                MinWidth = 0,
            };
            button.Click += async (_, _) => await OpenUrlAsync(link.Url);
            AcknowledgementsHost.Children.Add(button);
        }
        AcknowledgementsHost.Children.Add(Text(" 等项目的灵感启发，以及许多同学的建言献策。在此向他们表示感谢。"));

        HighlightedHost.Children.Clear();
        if (_catalog.HighlightedDependency is { } highlighted)
        {
            HighlightedHost.Children.Add(new TextBlock
            {
                Text = highlighted.Title,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            if (!string.IsNullOrWhiteSpace(highlighted.Subtitle))
            {
                HighlightedHost.Children.Add(new TextBlock
                {
                    Text = highlighted.Subtitle,
                    FontSize = 12,
                    Opacity = 0.65,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            var open = new HyperlinkButton
            {
                Content = "打开项目链接",
                Padding = new Thickness(0),
                MinWidth = 0,
            };
            open.Click += async (_, _) => await OpenUrlAsync(highlighted.Url);
            HighlightedHost.Children.Add(open);
        }

        DependenciesHost.Children.Clear();
        foreach (var dependency in _catalog.Dependencies)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock
            {
                Text = dependency.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
            });
            row.Children.Add(new TextBlock
            {
                Text = dependency.Purpose,
                FontSize = 12,
                Opacity = 0.65,
            });
            DependenciesHost.Children.Add(row);
        }
    }

    private static TextBlock Text(string value) => new()
    {
        Text = value,
        TextWrapping = TextWrapping.Wrap,
    };

    private async Task OpenUrlAsync(string url)
    {
        try
        {
            if (!await Launcher.LaunchUriAsync(new Uri(url)))
            {
                ShowStatus("未能打开外部浏览器");
            }
        }
        catch
        {
            ShowStatus("未能打开外部浏览器");
        }
    }

    private void ShowStatus(string message)
    {
        StatusBar.Severity = InfoBarSeverity.Warning;
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private async void OpenRepository_Click(object sender, RoutedEventArgs e)
    {
        await OpenUrlAsync(_catalog.RepositoryUrl);
    }

    private async void ShowLicense_Click(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var text = await ReadAssetTextAsync(Path.Combine("Licenses", "LICENSE"));
        if (text is null)
        {
            ShowStatus("许可证文件缺失");
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Mozilla Public License 2.0",
            Content = new ScrollViewer
            {
                MaxHeight = 480,
                Content = new TextBlock
                {
                    Text = text,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                },
            },
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
    }

    private async void ShowBundledLicenses_Click(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var sections = new List<string>();
        foreach (var entry in _catalog.BundledAssetLicenses)
        {
            var relative = entry.Asset.Contains("dorm_electricity", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine("Licenses", "dorm_electricity.LICENSE")
                : entry.Asset.Contains("github_mark", StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine("Licenses", "github_mark.LICENSE")
                    : entry.Asset.Contains("cmp_apache", StringComparison.OrdinalIgnoreCase)
                        ? Path.Combine("open_source", "cmp_apache_2_0.LICENSE")
                        : null;
            if (relative is null) continue;
            var text = await ReadAssetTextAsync(relative);
            if (text is null) continue;
            sections.Add($"==== {string.Join(" / ", entry.Packages)} ====\n{text}");
        }
        if (sections.Count == 0)
        {
            ShowStatus("没有可显示的第三方许可证");
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "第三方依赖许可证",
            Content = new ScrollViewer
            {
                MaxHeight = 480,
                Content = new TextBlock
                {
                    Text = string.Join("\n\n", sections),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                },
            },
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
    }

    private static async Task<string?> ReadAssetTextAsync(string relative)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", relative);
            return File.Exists(path) ? await File.ReadAllTextAsync(path) : null;
        }
        catch
        {
            return null;
        }
    }
}
