using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyChu_WinUI.Controls;
using MyChu_WinUI.Features.CourseRecord;

namespace MyChu_WinUI.Pages;

public sealed record CourseRecordContext(string SemesterId, string CourseKey, string CourseName, DateOnly Date);

/// <summary>课程记录：本地笔记（对照原版 CourseRecordPage 的笔记部分；回放/字幕/AI 摘要未移植）。</summary>
public sealed partial class CourseRecordPage : Page
{
    private CourseRecordContext? _context;

    public CourseRecordPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _context = e.Parameter as CourseRecordContext;
        if (_context is null) return;
        SubtitleText.Text = $"{_context.CourseName} · {_context.Date:yyyy-MM-dd}";
        _ = LoadNotesAsync();
    }

    private async Task LoadNotesAsync()
    {
        if (_context is null) return;
        var notes = await CourseRecordStore.LoadAsync(
            _context.CourseKey, CourseRecordStore.DayKey(_context.Date));
        NotesHost.Children.Clear();
        EmptyText.Visibility = notes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var note in notes)
        {
            NotesHost.Children.Add(BuildNote(note));
        }
    }

    private FrameworkElement BuildNote(CourseNote note)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = note.Text, TextWrapping = TextWrapping.Wrap });
        if (note.Tags.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.Join(" ", note.Tags.Select(tag => "#" + tag)),
                FontSize = 12,
                Foreground = SettingCard.Resource("TextFillColorSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        panel.Children.Add(new TextBlock
        {
            Text = note.CreatedAt.ToString("yyyy-MM-dd HH:mm"),
            FontSize = 12,
            Opacity = 0.6,
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var editButton = new Button { Content = "编辑" };
        editButton.Click += async (_, _) => await EditNoteAsync(note);
        actions.Children.Add(editButton);
        var moveButton = new Button { Content = "迁移" };
        moveButton.Click += async (_, _) => await MoveNoteAsync(note);
        actions.Children.Add(moveButton);
        var deleteButton = new Button { Content = "删除" };
        deleteButton.Click += async (_, _) =>
        {
            if (await CourseRecordStore.DeleteAsync(note.Id))
            {
                StatusText.Text = "已删除笔记";
                await LoadNotesAsync();
            }
        };
        actions.Children.Add(deleteButton);
        panel.Children.Add(actions);

        return new Border
        {
            Background = SettingCard.Resource("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = SettingCard.Resource("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
            Child = panel,
        };
    }

    private async void SaveNote_Click(object sender, RoutedEventArgs e)
    {
        if (_context is null) return;
        var text = NoteBox.Text.Trim();
        if (text.Length == 0)
        {
            StatusText.Text = "请先写点内容再保存。";
            return;
        }
        var saved = await CourseRecordStore.AddAsync(
            _context.CourseKey, CourseRecordStore.DayKey(_context.Date), text, TagBox.Text);
        if (saved is null)
        {
            StatusText.Text = "未能保存到本机，请重试。";
            return;
        }
        NoteBox.Text = string.Empty;
        TagBox.Text = string.Empty;
        StatusText.Text = "已保存笔记";
        await LoadNotesAsync();
    }

    private async Task EditNoteAsync(CourseNote note)
    {
        if (XamlRoot is null) return;
        var textBox = new TextBox
        {
            Text = note.Text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 88,
        };
        var tagBox = new TextBox
        {
            Text = string.Join(",", note.Tags),
            PlaceholderText = "标签（用逗号分隔，可选）",
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(textBox);
        panel.Children.Add(tagBox);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "编辑笔记",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (await CourseRecordStore.UpdateAsync(note.Id, textBox.Text, tagBox.Text))
        {
            StatusText.Text = "已更新笔记";
            await LoadNotesAsync();
        }
        else
        {
            StatusText.Text = "笔记内容不能为空。";
        }
    }

    private async Task MoveNoteAsync(CourseNote note)
    {
        if (XamlRoot is null || _context is null) return;
        var noteDate = DateOnly.TryParse(note.DayKey, out var parsed) ? parsed : _context.Date;
        var picker = new CalendarDatePicker
        {
            Header = "目标日期",
            Date = new DateTimeOffset(noteDate.ToDateTime(TimeOnly.MinValue)),
            MinDate = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
            MaxDate = new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "迁移到日期",
            Content = picker,
            PrimaryButtonText = "迁移",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (picker.Date is not { } picked) return;
        var target = DateOnly.FromDateTime(picked.Date);
        if (await CourseRecordStore.MoveAsync(note.Id, _context.CourseKey, CourseRecordStore.DayKey(target)))
        {
            StatusText.Text = $"已迁移到 {target:yyyy-MM-dd}";
            await LoadNotesAsync();
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }
}
