using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MyChu_WinUI.Controls;
using MyChu_WinUI.Services;
using Windows.System;

namespace MyChu_WinUI.Pages;

/// <summary>关于（对照 Flutter about_page）：开发人员、项目交流、赞赏与开源信息。</summary>
public sealed partial class AboutPage : Page
{
    private sealed record Developer(string Name, string ProfileUrl, string? Email, string Role);

    private static readonly Developer[] Developers =
    [
        new("mhunice", "https://github.com/mhunice", null, "WinUI 版作者"),
        new("Rinn", "https://github.com/RinnMoe", "mychu@rinn.moe", "原版作者"),
    ];

    private static readonly string[] Contributors =
    [
        "znm2500", "Qishihe", "lzy718cr-code",
    ];

    public AboutPage()
    {
        InitializeComponent();
        VersionText.Text = $"Windows v{AppVersionInfo.Version}";
        RenderDevelopers();
        RenderAbout();
    }

    private void Scroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ContentPanel.Width = Math.Min(760, e.NewSize.Width);
    }

    private void RenderDevelopers()
    {
        DevelopersHost.Children.Clear();
        var card = new StackPanel { Spacing = 10 };
        foreach (var developer in Developers)
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock
            {
                Text = $"开发者 · {developer.Role}",
                FontSize = 12,
                Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
            });
            labels.Children.Add(new TextBlock
            {
                Text = developer.Name,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
            });
            row.Children.Add(labels);
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (developer.ProfileUrl.Length > 0)
            {
                var github = new Button { Content = "GitHub" };
                github.Click += async (_, _) => await OpenUrlAsync(developer.ProfileUrl);
                actions.Children.Add(github);
            }
            if (developer.Email is { Length: > 0 } email)
            {
                var mail = new Button { Content = "发送邮件" };
                mail.Click += async (_, _) => await OpenUrlAsync($"mailto:{email}");
                actions.Children.Add(mail);
            }
            if (actions.Children.Count > 0)
            {
                Grid.SetColumn(actions, 1);
                row.Children.Add(actions);
            }
            card.Children.Add(row);
        }
        card.Children.Add(new TextBlock
        {
            Text = "贡献者（按时间顺序）",
            FontSize = 12,
            Style = (Style)Application.Current.Resources["SettingCardSecondaryTextStyle"],
        });
        card.Children.Add(new TextBlock
        {
            Text = string.Join(", ", Contributors),
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        });
        DevelopersHost.Children.Add(WrapCard(card));
    }

    private void RenderAbout()
    {
        AboutHost.Children.Clear();
        AboutHost.Children.Add(SettingCard.Create(
            "\uE8BD", "建言献策", "分享你遇到的问题或建议", null,
            () => _ = OpenUrlAsync("https://github.com/mhunice/my_chu_windows/issues")));
        AboutHost.Children.Add(SettingCard.Create(
            "\uE8B9", "赞赏", "支持本项目", null,
            () => _ = ShowAppreciationAsync()));
        AboutHost.Children.Add(SettingCard.Create(
            "\uE943", "开源信息", "本项目基于MPL v2开源", null,
            () => Frame.Navigate(typeof(OpenSourcePage))));
    }

    private static Border WrapCard(UIElement content) => new()
    {
        Style = (Style)Application.Current.Resources["SettingCardBorderStyle"],
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16, 12, 16, 12),
        Child = content,
    };

    private async Task ShowAppreciationAsync()
    {
        if (XamlRoot is null) return;
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = "赞赏完全自愿，MyCHU是免费项目。",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "若您希望对本项目开发工作进行赞助，请在备注中注明【MyCHU开发赞助】以及您的称呼或联系邮箱，您的赞助金将完全用于MyCHU相关开发并会在赞助者栏中展示。",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        });
        panel.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("ms-appx:///Assets/images/appreciation_wechat.png")),
            Width = 220,
            Height = 220,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "微信赞赏码",
            FontSize = 12,
            Opacity = 0.65,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "赞赏",
            Content = new ScrollViewer { MaxHeight = 520, Content = panel },
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
    }

    private async Task OpenUrlAsync(string url)
    {
        try
        {
            if (!await Launcher.LaunchUriAsync(new Uri(url)))
            {
                ShowStatus("未能打开链接");
            }
        }
        catch
        {
            ShowStatus("未能打开链接");
        }
    }

    private void ShowStatus(string message)
    {
        StatusBar.Severity = InfoBarSeverity.Warning;
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }
}
