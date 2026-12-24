using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Controls;
using MyChu_WinUI.Features.AcademicSchedule;
using MyChu_WinUI.Features.FriendSchedule;
using MyChu_WinUI.Services;

namespace MyChu_WinUI.Pages;

/// <summary>好友课表管理：分享（按学号发送）、接收（收件箱 → 领取 → 命名保存）、好友列表（查看/重命名/删除）。</summary>
public sealed partial class FriendSchedulePage : Page
{
    private static readonly (int Start, int End)[] Periods =
    [
        (8 * 60 + 30, 9 * 60 + 15), (9 * 60 + 20, 10 * 60 + 5),
        (10 * 60 + 25, 11 * 60 + 10), (11 * 60 + 15, 12 * 60),
        (14 * 60, 14 * 60 + 45), (14 * 60 + 50, 15 * 60 + 35),
        (15 * 60 + 55, 16 * 60 + 40), (16 * 60 + 45, 17 * 60 + 30),
        (19 * 60, 19 * 60 + 45), (19 * 60 + 50, 20 * 60 + 35),
        (20 * 60 + 40, 21 * 60 + 25),
    ];

    private readonly FriendScheduleTransferService _transfer = new();
    private readonly FriendScheduleStore _store = new();

    public FriendSchedulePage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var own = OwnStudentId();
        SubtitleText.Text = own is null
            ? "请先登录校园账号（需要学号）"
            : $"我的学号 {own}";
        await RefreshFriendsAsync();
    }

    private static string? OwnStudentId()
    {
        var username = SilentLoginService.Load()?.Username;
        return FriendScheduleTransferService.IsStudentId(username) ? username : null;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private void ShowStatus(string message, InfoBarSeverity severity)
    {
        StatusBar.Severity = severity;
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    // ---------- 分享 ----------

    private async void ShareButton_Click(object sender, RoutedEventArgs e)
    {
        var own = OwnStudentId();
        if (own is null)
        {
            ShowStatus("请先登录校园账号（需要学号）", InfoBarSeverity.Warning);
            return;
        }
        var recipient = ShareStudentBox.Text.Trim();
        if (!FriendScheduleTransferService.IsStudentId(recipient))
        {
            ShowStatus("请填写正确的学号", InfoBarSeverity.Warning);
            return;
        }
        ShareButton.IsEnabled = false;
        try
        {
            var (document, error) = await BuildShareDocumentAsync(own);
            if (document is null)
            {
                ShowStatus(error ?? "本学期没有可分享的课程", InfoBarSeverity.Warning);
                return;
            }
            var share = await _transfer.CreateAsync(document, own, recipient);
            ShowStatus(
                $"已发送给 {recipient}，提醒好友在 24 小时内接收（{share.ExpiresAt.ToLocalTime():MM-dd HH:mm} 到期）",
                InfoBarSeverity.Success);
            ShareStudentBox.Text = string.Empty;
        }
        catch (FriendScheduleTransferException exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
        finally
        {
            ShareButton.IsEnabled = true;
        }
    }

    private async Task<(FriendScheduleDocument? Document, string? Error)> BuildShareDocumentAsync(string own)
    {
        var schedule = await ScheduleStore.LoadAsync();
        if (schedule is null) return (null, "当前没有个人课表，无法分享");
        var (entries, deleted) = await new PersonalScheduleStore().LoadAsync(schedule.SemesterId);
        var effective = schedule.WithPersonal(entries, deleted).EffectiveEntries();
        var monday = AcademicTermCalendar.DateFor(schedule, 1, 1);
        if (monday is null) return (null, "课表尚未加载完整，请稍后再试");
        var maxWeek = Math.Clamp(schedule.MaxWeek, FriendScheduleLimits.MinMaxWeek, FriendScheduleLimits.MaxMaxWeek);
        var periods = Periods
            .Select((period, index) => new FriendSchedulePeriod(index + 1, period.Start, period.End))
            .ToList();
        var sourceId = await FriendScheduleShareIdentity.GetOrCreateAsync(own);
        var courses = new List<FriendScheduleCourse>();
        foreach (var entry in effective)
        {
            if (string.IsNullOrWhiteSpace(entry.CourseName)) continue;
            if (entry.Weekday is < 1 or > 7) continue;
            if (entry.StartPeriod < 1 || entry.EndPeriod > periods.Count ||
                entry.EndPeriod < entry.StartPeriod) continue;
            var weeks = entry.Weeks.Where(week => week >= 1 && week <= maxWeek)
                .Distinct().OrderBy(week => week).ToList();
            var practiceWeeks = entry.PracticeWeeks.Where(week => week >= 1 && week <= maxWeek)
                .Distinct().OrderBy(week => week).ToList();
            courses.Add(new FriendScheduleCourse(
                FriendScheduleFormat.RandomToken(9),
                SanitizeText(entry.CourseName, FriendScheduleLimits.MaxCourseNameLength),
                entry.Weekday,
                entry.StartPeriod,
                entry.EndPeriod,
                weeks,
                practiceWeeks,
                SanitizeText(entry.Teacher, FriendScheduleLimits.MaxTeacherLength),
                SanitizeText(entry.Location, FriendScheduleLimits.MaxLocationLength)));
        }
        if (courses.Count == 0) return (null, "本学期没有可分享的课程");
        var label = SanitizeText(
            string.IsNullOrWhiteSpace(schedule.SemesterLabel) ? "课表" : schedule.SemesterLabel,
            FriendScheduleLimits.MaxSemesterLabelLength);
        var semesterKey = FriendScheduleFormat.SemesterKey(
            schedule.SemesterId.Length > 0 ? schedule.SemesterId : schedule.SemesterLabel);
        if (semesterKey.Length == 0)
        {
            semesterKey = $"semester-{FriendScheduleFormat.FormatDate(monday.Value)}";
        }
        var document = new FriendScheduleDocument(
            sourceId,
            DateTimeOffset.Now,
            semesterKey,
            label.Length == 0 ? "课表" : label,
            new FriendScheduleCalendar(monday.Value, FriendScheduleFormat.Timezone, maxWeek, periods),
            FriendScheduleFormat.SortCourses(courses));
        var encoded = Encoding.UTF8.GetBytes(FriendScheduleFormat.Encode(document));
        var validation = FriendScheduleValidator.ValidateBytes(encoded);
        if (!validation.IsValid) return (null, "课表数据不满足分享格式要求");
        return (validation.Document, null);
    }

    private static string SanitizeText(string raw, int maxLength)
    {
        var cleaned = new string((raw ?? string.Empty)
            .Where(character => !char.IsControl(character))
            .ToArray()).Trim();
        var runes = cleaned.EnumerateRunes().ToList();
        return runes.Count <= maxLength
            ? cleaned
            : string.Concat(runes.Take(maxLength).Select(rune => rune.ToString()));
    }

    // ---------- 接收 ----------

    private async void QueryInboxButton_Click(object sender, RoutedEventArgs e)
    {
        var own = OwnStudentId();
        if (own is null)
        {
            ShowStatus("请先登录校园账号（需要学号）", InfoBarSeverity.Warning);
            return;
        }
        var senderId = ReceiveStudentBox.Text.Trim();
        if (!FriendScheduleTransferService.IsStudentId(senderId))
        {
            ShowStatus("请检查学号是否填写完整", InfoBarSeverity.Warning);
            return;
        }
        QueryInboxButton.IsEnabled = false;
        try
        {
            var items = await _transfer.ListInboxAsync(senderId, own);
            RenderInbox(items, senderId, own);
        }
        catch (FriendScheduleTransferException exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
        finally
        {
            QueryInboxButton.IsEnabled = true;
        }
    }

    private void RenderInbox(List<FriendScheduleInboxItem> items, string sender, string own)
    {
        InboxHost.Children.Clear();
        InboxEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        InboxEmptyText.Text = $"未找到来自 {sender} 的课表，请核对学号或让好友重发";
        foreach (var item in items)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
            };
            row.Children.Add(new TextBlock
            {
                Text = $"分享于 {item.ExpiresAt.ToLocalTime():MM-dd HH:mm} 到期",
                VerticalAlignment = VerticalAlignment.Center,
            });
            var receive = new Button { Content = "接收课表" };
            receive.Click += async (_, _) => await ReceiveAsync(item, sender, own, receive);
            row.Children.Add(receive);
            InboxHost.Children.Add(WrapCard(row));
        }
    }

    private async Task ReceiveAsync(
        FriendScheduleInboxItem item, string sender, string own, Button button)
    {
        if (XamlRoot is null) return;
        button.IsEnabled = false;
        try
        {
            var received = await _transfer.ReceiveAsync(item.ShareId, sender, own, item.ExpiresAt);
            var nameBox = new TextBox
            {
                Header = "好友备注名",
                Text = sender,
                PlaceholderText = "例如：室友小李",
            };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "接收好友课表",
                Content = nameBox,
                PrimaryButtonText = "保存课表",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await _store.ImportAsync(received.Document, nameBox.Text);
            await _transfer.ConfirmAsync(item.ShareId);
            ShowStatus("已保存好友课表", InfoBarSeverity.Success);
            InboxHost.Children.Clear();
            InboxEmptyText.Visibility = Visibility.Collapsed;
            await RefreshFriendsAsync();
        }
        catch (FriendScheduleTransferException exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    // ---------- 好友列表 ----------

    private async Task RefreshFriendsAsync()
    {
        var friends = await _store.ListFriendsAsync();
        FriendsHost.Children.Clear();
        FriendsEmptyText.Visibility = friends.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var friend in friends)
        {
            var panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(new TextBlock
            {
                Text = friend.Name,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 14,
            });
            panel.Children.Add(new TextBlock
            {
                Text = $"最近导入 {friend.LatestImportedAt.ToLocalTime():yyyy-MM-dd HH:mm}",
                FontSize = 12,
                Opacity = 0.65,
            });
            foreach (var semester in friend.Semesters)
            {
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(new TextBlock
                {
                    Text = $"{semester.SemesterLabel} · {semester.CourseCount} 门课",
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                });
                var view = new Button { Content = "查看" };
                view.Click += (_, _) => Frame.Navigate(
                    typeof(FriendScheduleViewPage),
                    new FriendScheduleViewContext(friend.Name, semester.SnapshotId));
                row.Children.Add(view);
                panel.Children.Add(row);
            }
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var rename = new Button { Content = "重命名" };
            var delete = new Button { Content = "删除" };
            rename.Click += async (_, _) => await RenameAsync(friend);
            delete.Click += async (_, _) => await DeleteAsync(friend);
            actions.Children.Add(rename);
            actions.Children.Add(delete);
            panel.Children.Add(actions);
            FriendsHost.Children.Add(WrapCard(panel));
        }
    }

    private async Task RenameAsync(FriendScheduleFriend friend)
    {
        if (XamlRoot is null) return;
        var nameBox = new TextBox { Header = "好友备注名", Text = friend.Name };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "重命名好友",
            Content = nameBox,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (await _store.RenameAsync(friend.FriendId, nameBox.Text))
        {
            ShowStatus("已重命名", InfoBarSeverity.Success);
            await RefreshFriendsAsync();
        }
        else
        {
            ShowStatus("名称不能为空", InfoBarSeverity.Warning);
        }
    }

    private async Task DeleteAsync(FriendScheduleFriend friend)
    {
        if (XamlRoot is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "删除好友课表？",
            Content = $"「{friend.Name}」的课表及其所有学期都会从这台设备删除。如需找回，请让好友重新发送。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (await _store.DeleteAsync(friend.FriendId))
        {
            ShowStatus("已删除好友课表", InfoBarSeverity.Success);
            await RefreshFriendsAsync();
        }
    }

    private static Border WrapCard(UIElement content) => new()
    {
        Background = SettingCard.Resource("CardBackgroundFillColorDefaultBrush"),
        BorderBrush = SettingCard.Resource("CardStrokeColorDefaultBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12, 10, 12, 10),
        Child = content,
    };
}
