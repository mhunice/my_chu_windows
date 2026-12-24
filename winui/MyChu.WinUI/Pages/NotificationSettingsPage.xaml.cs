using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Services;
using Windows.System;

namespace MyChu_WinUI.Pages;

/// <summary>通知与提醒设置（对照原版 TimeReminderCategory：课前/考试/待办截止）。</summary>
public sealed partial class NotificationSettingsPage : Page
{
    private ReminderSettings? _settings;
    private bool _loading;

    public NotificationSettingsPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            _settings = await ReminderSettingsStore.LoadAsync();
            CourseToggle.IsOn = _settings.CourseEnabled;
            CourseAdvanceBox.Value = _settings.CourseAdvanceMinutes;
            ExamToggle.IsOn = _settings.ExamEnabled;
            ExamAdvanceBox.Value = _settings.ExamAdvanceHours;
            DeadlineToggle.IsOn = _settings.DeadlineEnabled;
            DeadlineAdvanceBox.Value = _settings.DeadlineAdvanceHours;
            AutoStartToggle.IsOn = AutoStartService.IsEnabled();
            var preferences = await PreferencesStore.LoadAsync();
            CloseBehaviorPicker.SelectedIndex = preferences.CloseBehavior switch { "tray" => 1, "exit" => 2, _ => 0 };
        }
        finally
        {
            _loading = false;
        }
    }

    private async void CloseBehavior_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CloseBehaviorPicker.SelectedItem is not ComboBoxItem { Tag: string behavior }) return;
        var preferences = await PreferencesStore.LoadAsync();
        preferences.CloseBehavior = behavior;
        await PreferencesStore.SaveAsync(preferences);
        StatusText.Text = "关闭窗口行为已保存";
    }

    private async void Setting_Toggled(object sender, RoutedEventArgs e)
    {
        await SaveFromUiAsync();
    }

    private async void AutoStart_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var enabled = AutoStartToggle.IsOn;
        var (ok, message) = await AutoStartService.SetEnabledAsync(enabled);
        if (!ok)
        {
            StatusText.Text = message ?? "未能修改开机自启动设置";
            _loading = true;
            try
            {
                AutoStartToggle.IsOn = AutoStartService.IsEnabled();
            }
            finally
            {
                _loading = false;
            }
            return;
        }
        var preferences = await PreferencesStore.LoadAsync();
        preferences.AutoStart = enabled;
        await PreferencesStore.SaveAsync(preferences);
        StatusText.Text = enabled ? "已加入开机自启动" : "已取消开机自启动";
    }

    private async void Advance_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        await SaveFromUiAsync();
    }

    private async Task SaveFromUiAsync()
    {
        if (_loading || _settings is null) return;
        var settings = new ReminderSettings
        {
            CourseEnabled = CourseToggle.IsOn,
            CourseAdvanceMinutes = ToInt(CourseAdvanceBox.Value, _settings.CourseAdvanceMinutes),
            ExamEnabled = ExamToggle.IsOn,
            ExamAdvanceHours = ToInt(ExamAdvanceBox.Value, _settings.ExamAdvanceHours),
            DeadlineEnabled = DeadlineToggle.IsOn,
            DeadlineAdvanceHours = ToInt(DeadlineAdvanceBox.Value, _settings.DeadlineAdvanceHours),
        };
        settings.Clamp();
        if (!await ReminderSettingsStore.SaveAsync(settings))
        {
            StatusText.Text = "保存提醒设置失败，请重试。";
            return;
        }
        _settings = settings;
        _loading = true;
        try
        {
            CourseAdvanceBox.Value = settings.CourseAdvanceMinutes;
            ExamAdvanceBox.Value = settings.ExamAdvanceHours;
            DeadlineAdvanceBox.Value = settings.DeadlineAdvanceHours;
        }
        finally
        {
            _loading = false;
        }
        StatusText.Text = "提醒设置已保存";
    }

    private static int ToInt(double value, int fallback) => double.IsNaN(value) ? fallback : (int)value;

    private async void OpenSystemSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri("ms-settings:notifications"));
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
