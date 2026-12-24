using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyChu_WinUI.Pages;
using MyChu_WinUI.Services;

namespace MyChu_WinUI;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 840));

        // Keep every page usable when the window is resized down: the
        // presenter enforces a minimum size below which layouts would clip.
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 620;
            presenter.PreferredMinimumHeight = 420;
        }

        NavFrame.Navigate(typeof(HomePage));
        _ = ApplyThemeAsync();
    }

    private async Task ApplyThemeAsync()
    {
        try
        {
            var preferences = await PreferencesStore.LoadAsync();
            ThemeApplier.Apply(Content as FrameworkElement, preferences);
        }
        catch
        {
        }
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        if (NavFrame.CanGoBack)
        {
            NavFrame.GoBack();
        }
    }

    // ItemInvoked fires on every click, even when the item is already selected.
    // SelectionChanged alone leaves the user stranded on a module page because
    // the nav selection never changes when modules are opened from the catalog.
    private void NavView_ItemInvoked(
        NavigationView sender,
        NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked) return;
        if (args.InvokedItemContainer is not NavigationViewItem item) return;
        NavigateToTag(item.Tag as string);
    }

    private void NavigateToTag(string? tag)
    {
        var page = tag switch
        {
            "home" => typeof(HomePage),
            "apps" => typeof(AppsPage),
            "schedule" => typeof(SchedulePage),
            "map" => typeof(MyChu_WinUI.Features.CampusMap.MapPage),
            "settings" => typeof(SettingsPage),
            "about" => typeof(AboutPage),
            _ => null,
        };
        if (page != null && NavFrame.CurrentSourcePageType != page)
        {
            NavFrame.Navigate(page);
        }
    }
}
