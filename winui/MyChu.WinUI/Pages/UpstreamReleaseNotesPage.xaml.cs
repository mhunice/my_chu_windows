using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

/// <summary>Android 原版日志独立页面，不与 Windows 发布记录混排。</summary>
public sealed partial class UpstreamReleaseNotesPage : Page
{
    public UpstreamReleaseNotesPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var releases = await ReleaseNotesService.LoadUpstreamAsync();
        EmptyText.Visibility = releases.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ReleasesHost.Children.Clear();
        for (var index = 0; index < releases.Count; index++)
        {
            ReleasesHost.Children.Add(ReleaseNotesPage.BuildRelease(releases[index], index == 0, "Android 原版"));
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
        else Frame.Navigate(typeof(ReleaseNotesPage));
    }

    private void Scroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ContentPanel.Width = Math.Min(760, e.NewSize.Width);
    }
}
