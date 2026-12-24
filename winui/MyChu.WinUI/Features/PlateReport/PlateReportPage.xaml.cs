using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace MyChu_WinUI.Features.PlateReport;

public sealed partial class PlateReportPage : Page
{
    private readonly PlateReportService _service = new();
    private PlateConfig? _config;
    private bool _loading;

    public PlateReportPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await LoadConfigAsync();
    }

    private async Task LoadConfigAsync()
    {
        if (_loading) return;
        _loading = true;
        StatusText.Text = "正在加载配置…";
        try
        {
            _config = await _service.FetchConfigAsync();
            if (!_config.Enabled)
            {
                StatusText.Text = "该功能暂未开放。";
                ReportButton.IsEnabled = false;
                return;
            }
            CampusPicker.ItemsSource = _config.Campuses.Select(c => c.Name).ToList();
            ReasonPicker.ItemsSource = _config.Reasons.Select(r => r.Name).ToList();
            if (_config.Campuses.Count > 0) CampusPicker.SelectedIndex = 0;
            if (_config.Reasons.Count > 0) ReasonPicker.SelectedIndex = 0;
            StatusText.Text = "已加载。";
        }
        catch (PlateReportException error)
        {
            StatusText.Text = error.Message;
        }
        catch (Exception error)
        {
            StatusText.Text = "配置加载失败：" + error.Message;
        }
        finally { _loading = false; }
    }

    private string? ReadPlate(TextBox box)
    {
        var plate = PlateReportService.NormalizePlate(box.Text);
        if (!System.Text.RegularExpressions.Regex.IsMatch(plate, @"^[\u4e00-\u9fa5][A-Z0-9]{5,8}$"))
        {
            StatusText.Text = "车牌号格式不正确。";
            return null;
        }
        return plate;
    }

    private async void QueryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var plate = ReadPlate(QueryPlateBox);
        if (plate is null) return;
        _loading = true;
        QueryResultText.Visibility = Visibility.Collapsed;
        StatusText.Text = "正在查询…";
        try
        {
            var result = await _service.QueryAsync(plate, CancellationToken.None);
            var campusDetail = result.ByCampus.Count > 0
                ? string.Join(" · ", result.ByCampus.Select(kvp => $"{kvp.Key} {kvp.Value} 次"))
                : string.Empty;
            var lines = new List<string>
            {
                $"车牌 {plate}：共 {result.Count} 次记录",
                campusDetail,
                result.LastAt is not null ? $"最近一次：{result.LastAt}" : "",
            };
            QueryResultText.Text = string.Join("\n", lines.Where(l => l.Length > 0));
            QueryResultText.Visibility = Visibility.Visible;
            StatusText.Text = "查询完成。";
        }
        catch (PlateReportException error)
        {
            StatusText.Text = error.Message;
        }
        catch (Exception error) { StatusText.Text = "查询失败：" + error.Message; }
        finally { _loading = false; }
    }

    private async void ReportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _config is null) return;
        var plate = ReadPlate(ReportPlateBox);
        if (plate is null) return;
        if (CampusPicker.SelectedIndex < 0 || ReasonPicker.SelectedIndex < 0)
        {
            StatusText.Text = "请选择校区和原因。";
            return;
        }
        var campus = _config.Campuses[CampusPicker.SelectedIndex];
        var reason = _config.Reasons[ReasonPicker.SelectedIndex];
        _loading = true;
        ReportResultText.Visibility = Visibility.Collapsed;
        StatusText.Text = "正在提交登记…";
        try
        {
            var result = await _service.ReportAsync(plate, reason.Key, campus.Key, CancellationToken.None);
            ReportResultText.Text = $"登记成功。该车牌累计 {result.Total} 次。";
            ReportResultText.Visibility = Visibility.Visible;
            StatusText.Text = "登记完成。";
        }
        catch (PlateReportException error) { StatusText.Text = error.Message; }
        catch (Exception error) { StatusText.Text = "登记失败：" + error.Message; }
        finally { _loading = false; }
    }

    private async void QueryPlateBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) QueryButton_Click(sender, e);
    }
}
