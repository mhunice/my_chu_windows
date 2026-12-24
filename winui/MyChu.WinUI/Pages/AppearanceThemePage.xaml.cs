using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

public sealed partial class AppearanceThemePage : Page
{
    private AppPreferences _preferences = new();
    private bool _loading;

    public AppearanceThemePage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _loading = true;
        try
        {
            _preferences = await PreferencesStore.LoadAsync();
            AutoRadio.IsChecked = _preferences.ThemeMode == "auto";
            LightRadio.IsChecked = _preferences.ThemeMode == "light";
            DarkRadio.IsChecked = _preferences.ThemeMode == "dark";
            PureBlackToggle.IsOn = _preferences.PureBlack;
        }
        finally
        {
            _loading = false;
        }
    }

    private void Scroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ContentPanel.Width = Math.Min(1000, e.NewSize.Width);
    }

    private async void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _preferences.ThemeMode = AutoRadio.IsChecked == true
            ? "auto"
            : LightRadio.IsChecked == true ? "light" : "dark";
        await SaveAndApplyAsync();
    }

    private async void PureBlackToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _preferences.PureBlack = PureBlackToggle.IsOn;
        await SaveAndApplyAsync();
    }

    private async Task SaveAndApplyAsync()
    {
        await PreferencesStore.SaveAsync(_preferences);
        ThemeApplier.Apply(App.MainWindowInstance?.Content as FrameworkElement, _preferences);
    }
}
