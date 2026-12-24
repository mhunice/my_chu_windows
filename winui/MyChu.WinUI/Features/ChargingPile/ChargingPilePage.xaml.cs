using System.Net.Http;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyChu_WinUI.Features.ChargingPile;

public sealed partial class ChargingPilePage : Page
{
    private readonly ChargingPileService _service = new();
    private readonly List<ChargingPileAreaView> _allAreas = [];
    private bool _loading;

    public ChargingPilePage()
    {
        InitializeComponent();
        Loaded += ChargingPilePage_Loaded;
    }

    private async void ChargingPilePage_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_loading) return;
        _loading = true;
        LoadingRing.IsActive = true;
        ErrorBar.IsOpen = false;
        SummaryText.Text = "正在读取全校充电桩状态…";

        try
        {
            var result = await _service.LoadAsync();
            _allAreas.Clear();
            _allAreas.AddRange(result.Areas);
            SummaryText.Text = result.Summary;
            LoadedText.Text = "更新于 " + result.LoadedAt.ToLocalTime().ToString("HH:mm:ss");
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            ShowError("请求超时，请检查网络后重试。");
        }
        catch (HttpRequestException)
        {
            ShowError("暂时无法连接充电桩数据源，请稍后重试。");
        }
        catch (Exception error)
        {
            ShowError("充电桩数据暂时不可用：" + error.Message);
        }
        finally
        {
            LoadingRing.IsActive = false;
            _loading = false;
        }
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
        SummaryText.Text = "数据源暂不可用";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = SearchBox.Text.Trim();
        var filtered = string.IsNullOrEmpty(query)
            ? _allAreas
            : _allAreas.Where(area =>
                area.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                area.Location.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                area.Devices.Any(device =>
                    device.Code.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    device.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .ToList();

        AreaList.ItemsSource = filtered;
        EmptyPanel.Visibility = filtered.Count == 0 && _allAreas.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void AreaItem_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not ChargingPileAreaView area)
        {
            return;
        }

        var list = new ListView
        {
            ItemsSource = area.Devices,
            SelectionMode = ListViewSelectionMode.None,
            ItemTemplate = (DataTemplate)Resources["DeviceTemplate"],
            MaxHeight = 440,
            MinWidth = 520,
        };

        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(area.Location)
                ? area.FreeText
                : $"{area.Location} · {area.FreeText}",
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap,
        });
        if (area.Devices.Count == 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = "该分区本次没有可用的逐台设备状态。",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.72,
            });
        }
        else
        {
            content.Children.Add(list);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = area.Name,
            Content = content,
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
    }
}
