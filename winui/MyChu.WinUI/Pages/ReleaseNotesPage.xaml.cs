using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;
using Windows.System;

namespace MyChu_WinUI.Pages;

public sealed partial class ReleaseNotesPage : Page
{
    public ReleaseNotesPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var releases = await ReleaseNotesService.LoadAsync();
        VersionText.Text = $"Windows v{AppVersionInfo.Version} · 当前安装版本";
        EmptyText.Visibility = releases.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ReleasesHost.Children.Clear();
        for (var index = 0; index < releases.Count; index++)
        {
            ReleasesHost.Children.Add(BuildRelease(releases[index], index == 0));
        }
    }

    internal static FrameworkElement BuildRelease(AppRelease release, bool expanded, string platform = "Windows")
    {
        var content = new StackPanel { Spacing = 6 };
        if (release.Sections.Count == 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = "本版本更新内容暂未收录",
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else
        {
            foreach (var section in release.Sections)
            {
                if (!string.IsNullOrWhiteSpace(section.Title))
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = section.Title,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, 4, 0, 0),
                    });
                }
                foreach (var entry in section.Entries)
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = "· " + entry,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(8, 0, 0, 0),
                    });
                }
            }
        }
        return new Expander
        {
            Header = string.IsNullOrEmpty(release.Date)
                ? $"{platform} v{release.Version}"
                : $"{platform} v{release.Version} · {release.Date}",
            IsExpanded = expanded,
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    private void UpstreamButton_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(UpstreamReleaseNotesPage));
    }

    private async void ReleasesButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri("https://github.com/mhunice/my_chu_windows/releases"));
        }
        catch
        {
        }
    }

    private void Scroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ContentPanel.Width = Math.Min(760, e.NewSize.Width);
    }
}
