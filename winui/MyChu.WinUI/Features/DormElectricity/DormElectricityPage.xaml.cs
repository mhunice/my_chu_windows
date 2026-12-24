using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace MyChu_WinUI.Features.DormElectricity;

public sealed record SavedMeter(string Id, string? Name, ElectricityBalance Balance);

public sealed record SavedRecord(string Label, List<SavedMeter> Meters);

public sealed partial class DormElectricityPage : Page
{
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyCHU",
        "dorm_electricity.json");

    private readonly DormElectricitySessionService _service = new();
    private DormCatalog? _catalog;
    private DormGroup? _group;
    private DormBuilding? _building;
    private DormFloor? _floor;
    private DormRoom? _room;
    private SavedRecord? _record;
    private string _month = $"{DateTime.Now:yyyy-MM}";
    private ElectricityPeriod _period = new(ElectricityScale.Week, DateTime.Now);
    private bool _initializingPeriod;
    private readonly Dictionary<string, (DateTimeOffset At, ElectricityBill Value)> _billCache = new();
    private readonly Dictionary<string, (DateTimeOffset At, List<ElectricityDailyUsage> Value)> _dailyCache = new();
    private readonly SemaphoreSlim _querySlots = new(4, 4);
    private bool _loading;
    private bool _catalogLoading;
    private bool _updatingPickers;
    private CancellationTokenSource? _billingRequest;
    private CancellationTokenSource _pageLifetime = new();

    public DormElectricityPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_pageLifetime.IsCancellationRequested) _pageLifetime = new();
        await EnsureCatalogAsync();
        var months = new List<string>();
        var cursor = DateTime.Now;
        for (var index = 0; index < 6; index++)
        {
            months.Add(cursor.ToString("yyyy-MM"));
            cursor = cursor.AddMonths(-1);
        }
        _initializingPeriod = true;
        ScalePicker.ItemsSource = new[] { "周", "月", "年" };
        ScalePicker.SelectedIndex = 0;
        BillingMonthPicker.ItemsSource = months;
        BillingMonthPicker.SelectedIndex = 0;
        _initializingPeriod = false;
        await LoadSavedAsync();
        if (_record is null) PickerCard.Visibility = Visibility.Visible;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _billingRequest?.Cancel();
        _pageLifetime.Cancel();
        base.OnNavigatedFrom(e);
    }

    private async Task LoadSavedAsync()
    {
        try
        {
            if (!File.Exists(StorePath)) return;
            var json = await File.ReadAllTextAsync(StorePath);
            var document = JsonDocument.Parse(json);
            var label = document.RootElement.GetProperty("label").GetString() ?? string.Empty;
            var meters = new List<SavedMeter>();
            foreach (var meter in document.RootElement.GetProperty("meters").EnumerateArray())
            {
                var id = meter.GetProperty("id").GetString() ?? string.Empty;
                var name = meter.TryGetProperty("name", out var nameElement) &&
                           nameElement.ValueKind == JsonValueKind.String
                    ? nameElement.GetString()
                    : null;
                var balanceElement = meter.GetProperty("balance");
                var fetchedAt = balanceElement.TryGetProperty("fetchedAt", out var fetched) &&
                                      DateTime.TryParse(fetched.GetString() ?? string.Empty, out var parsedFetched)
                    ? parsedFetched
                    : DateTime.UtcNow;
                meters.Add(new SavedMeter(
                    id,
                    name,
                    new ElectricityBalance(
                        Text(balanceElement, "total"),
                        Text(balanceElement, "prepaid"),
                        Text(balanceElement, "subsidy"),
                        Text(balanceElement, "totalKwh"),
                        Text(balanceElement, "status"),
                        Text(balanceElement, "readingTime"),
                        Text(balanceElement, "chargeType"),
                        fetchedAt)));
            }
            if (label.Length > 0 && meters.Count > 0)
            {
                _record = new SavedRecord(label, meters);
                RenderRecord();
            }
        }
        catch
        {
            // A broken saved file just means the user picks a room again.
        }
    }

    private static string? Text(JsonElement element, string field)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(field, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private async void ChangeRoomButton_Click(object sender, RoutedEventArgs e)
    {
        PickerCard.Visibility = PickerCard.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        await EnsureCatalogAsync();
    }

    private async Task EnsureCatalogAsync()
    {
        // The bundled catalog is independent of a balance/billing request.
        // Never skip initialization just because background billing is busy.
        if (_catalog is not null || _catalogLoading) return;
        _catalogLoading = true;
        PickerStatusText.Text = "正在读取宿舍目录…";
        try
        {
            _catalog = await DormCatalog.LoadAsync();
            _group = _catalog.Groups.FirstOrDefault();
            UpdatePickers();
            PickerStatusText.Text = string.Empty;
        }
        catch (Exception error)
        {
            PickerStatusText.Text = "宿舍目录读取失败：" + error.Message;
        }
        finally
        {
            _catalogLoading = false;
        }
    }

    private void UpdatePickers()
    {
        if (_catalog is null) return;
        _updatingPickers = true;
        try
        {
            GroupPicker.ItemsSource = _catalog.Groups.Select(group => group.DisplayName).ToList();
            var groupIndex = _group is null
                ? -1
                : _catalog.Groups.FindIndex(group => group.Code == _group.Code);
            GroupPicker.SelectedIndex = Math.Max(0, groupIndex);
            FillBuildingPicker();
        }
        finally
        {
            _updatingPickers = false;
        }
    }

    private void FillBuildingPicker()
    {
        var buildings = _catalog?.Buildings
            .Where(building => building.Group == _group?.Code)
            .ToList() ?? [];
        BuildingPicker.ItemsSource = buildings.Select(building => building.Name).ToList();
        _building = buildings.FirstOrDefault();
        BuildingPicker.SelectedIndex = _building is null ? -1 : 0;
        FillFloorPicker();
    }

    private void FillFloorPicker()
    {
        var floors = _building?.Floors ?? [];
        FloorPicker.ItemsSource = floors.Select(floor => floor.Name).ToList();
        _floor = floors.FirstOrDefault();
        FloorPicker.SelectedIndex = _floor is null ? -1 : 0;
        FillRoomPicker();
    }

    private void FillRoomPicker()
    {
        var rooms = _floor?.Rooms.Where(room => room.Selectable).ToList() ?? [];
        RoomPicker.ItemsSource = rooms.Select(room => RoomName(room)).ToList();
        _room = rooms.FirstOrDefault();
        RoomPicker.SelectedIndex = _room is null ? -1 : 0;
    }

    private void GroupPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingPickers || _catalog is null || GroupPicker.SelectedIndex < 0) return;
        var groupIndex = GroupPicker.SelectedIndex;
        if (groupIndex >= _catalog.Groups.Count) return;
        _group = _catalog.Groups[groupIndex];
        _updatingPickers = true;
        try { FillBuildingPicker(); }
        finally { _updatingPickers = false; }
        PickerStatusText.Text = string.Empty;
    }

    private void BuildingPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingPickers || BuildingPicker.SelectedIndex < 0) return;
        var buildings = _catalog?.Buildings
            .Where(building => building.Group == _group?.Code)
            .ToList() ?? [];
        if (BuildingPicker.SelectedIndex >= buildings.Count) return;
        _building = buildings[BuildingPicker.SelectedIndex];
        _updatingPickers = true;
        try { FillFloorPicker(); }
        finally { _updatingPickers = false; }
        PickerStatusText.Text = string.Empty;
    }

    private void FloorPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingPickers || _building is null || FloorPicker.SelectedIndex < 0) return;
        if (FloorPicker.SelectedIndex >= _building.Floors.Count) return;
        _floor = _building.Floors[FloorPicker.SelectedIndex];
        _updatingPickers = true;
        try { FillRoomPicker(); }
        finally { _updatingPickers = false; }
        PickerStatusText.Text = string.Empty;
    }

    private void RoomPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingPickers || _floor is null || RoomPicker.SelectedIndex < 0) return;
        var rooms = _floor.Rooms.Where(room => room.Selectable).ToList();
        if (RoomPicker.SelectedIndex >= rooms.Count) return;
        _room = rooms[RoomPicker.SelectedIndex];
    }

    private string RoomName(DormRoom room)
    {
        var prefix = $"{_building?.Area}{_building?.Name}{_floor?.Name}";
        return room.Name.StartsWith(prefix, StringComparison.Ordinal) &&
               room.Name.Length > prefix.Length
            ? room.Name[prefix.Length..]
            : room.Name;
    }

    private string? ReadMeter()
    {
        var meter = MeterBox.Text.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(meter, @"^\d{8,32}$"))
        {
            StatusText.Text = "请输入 8–32 位数字的电表号。";
            return null;
        }
        return meter;
    }

    private async Task QueryBalanceAsync()
    {
        if (_loading) return;
        var meter = ReadMeter();
        if (meter is null) return;
        _loading = true;
        SetBusy(true);
        StatusText.Text = "正在查询余额…";
        try
        {
            var balance = await _service.QueryBalanceAsync(meter, CancellationToken.None);
            var saved = new SavedMeter(meter, null, balance);
            _record = new SavedRecord($"电表 {meter}", [saved]);
            await SaveRecordAsync(_record);
            PickerStatusText.Text = $"已绑定电表 {meter}。";
            RenderRecord();
        }
        catch (DormElectricityException error)
        {
            StatusText.Text = error.Message;
        }
        catch (Exception error)
        {
            StatusText.Text = "查询失败：" + error.Message;
        }
        finally
        {
            _loading = false;
            SetBusy(false);
        }
    }

    private async void MeterBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            await QueryBalanceAsync();
        }
    }

    private async void BalanceButton_Click(object sender, RoutedEventArgs e)
    {
        await QueryBalanceAsync();
    }

    private async void ResolveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _room is null || _building is null || _floor is null)
        {
            PickerStatusText.Text = "请先选到房间。";
            return;
        }
        _loading = true;
        SetBusy(true);
        PickerStatusText.Text = "正在解析房间电表…";
        try
        {
            var buildingInfo = $"长安大学|{_building.Name}|{_floor.Name}|{_room.Name}";
            DormElectricityResponse response;
            List<ElectricityMeter> meters;
            try
            {
                response = await _service.ResolveRoomAsync(_room.Id, buildingInfo, CancellationToken.None);
                meters = ElectricityParser.Meters(response);
            }
            catch (DormElectricityException)
            {
                throw;
            }
            catch (Exception)
            {
                throw new DormElectricityException("empty");
            }
            if (meters.Count == 0)
            {
                throw new DormElectricityException("empty");
            }
            var label = $"{_group?.DisplayName} / {_building.Name} / {_floor.Name} / {RoomName(_room)}";
            var readings = new List<SavedMeter>();
            foreach (var meter in meters)
            {
                var balance = await _service.QueryBalanceAsync(meter.Id, CancellationToken.None);
                readings.Add(new SavedMeter(meter.Id, meter.Name, balance));
            }
            _record = new SavedRecord(label, readings);
            await SaveRecordAsync(_record);
            PickerStatusText.Text = $"已选择 {label}（{readings.Count} 块电表）。";
            RenderRecord();
        }
        catch (DormElectricityException error)
        {
            PickerStatusText.Text = error.Message;
        }
        catch (Exception error)
        {
            PickerStatusText.Text = "查询失败：" + error.Message;
        }
        finally
        {
            _loading = false;
            SetBusy(false);
        }
    }

    private async Task SaveRecordAsync(SavedRecord record)
    {
        try
        {
            var directory = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var meters = new List<Dictionary<string, object?>>();
            foreach (var meter in record.Meters)
            {
                var balance = new Dictionary<string, object?>
                {
                    ["total"] = meter.Balance.Total,
                    ["prepaid"] = meter.Balance.Prepaid,
                    ["subsidy"] = meter.Balance.Subsidy,
                    ["totalKwh"] = meter.Balance.TotalKwh,
                    ["status"] = meter.Balance.Status,
                    ["readingTime"] = meter.Balance.ReadingTime,
                    ["chargeType"] = meter.Balance.ChargeType,
                    ["fetchedAt"] = meter.Balance.FetchedAt.ToUniversalTime().ToString("O"),
                };
                var meterJson = new Dictionary<string, object?>
                {
                    ["id"] = meter.Id,
                    ["balance"] = balance,
                };
                if (meter.Name is not null) meterJson["name"] = meter.Name;
                meters.Add(meterJson);
            }
            var json = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["version"] = 2,
                ["label"] = record.Label,
                ["meters"] = meters,
            });
            await File.WriteAllTextAsync(StorePath, json);
        }
        catch
        {
            StatusText.Text = "记录未能保存到本机，重启后需重新选择宿舍。";
        }
    }

    private void RenderRecord()
    {
        if (_record is null) return;
        MeterCardsHost.Children.Clear();
        foreach (var meter in _record.Meters)
        {
            MeterCardsHost.Children.Add(CreateMeterCard(meter));
        }

        BillingHost.Visibility = Visibility.Visible;
        BillingCardsHost.Children.Clear();
        _ = LoadBillingAsync();
    }

    private FrameworkElement CreateMeterCard(SavedMeter meter)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock
        {
            Text = meter.Name is null
                ? $"电表 {meter.Id}"
                : $"{meter.Name} · 电表 {meter.Id[^4..]}",
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });

        var metrics = new Grid { ColumnSpacing = 8 };
        for (var index = 0; index < 4; index++)
        {
            metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        metrics.Children.Add(Metric(meter.Balance.Total ?? "—", "总余额", 0));
        metrics.Children.Add(Metric(meter.Balance.Prepaid ?? "—", "预付费", 1));
        metrics.Children.Add(Metric(meter.Balance.Subsidy ?? "—", "补贴", 2));
        metrics.Children.Add(Metric(meter.Balance.TotalKwh ?? "—", "总电量", 3));
        stack.Children.Add(metrics);

        var meta = string.Join(" · ", new[]
        {
            meter.Balance.Status is null ? null : $"状态 {meter.Balance.Status}",
            meter.Balance.ReadingTime is null ? null : $"读数时间 {meter.Balance.ReadingTime}",
            meter.Balance.ChargeType is null ? null : $"计费 {meter.Balance.ChargeType}",
            $"查询时间 {meter.Balance.FetchedAt:MM-dd HH:mm}",
        }.Where(value => value is not null));
        stack.Children.Add(new TextBlock
        {
            Text = meta,
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap,
        });

        return new Border
        {
            Background = Application.Current.Resources.TryGetValue(
                "CardBackgroundFillColorDefaultBrush", out var brush) &&
                brush is Microsoft.UI.Xaml.Media.Brush background
                ? background
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderBrush = Application.Current.Resources.TryGetValue(
                "CardStrokeColorDefaultBrush", out var stroke) &&
                stroke is Microsoft.UI.Xaml.Media.Brush strokeBrush
                ? strokeBrush
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = stack,
        };
    }

    private static FrameworkElement Metric(string value, string label, int column)
    {
        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 2,
        };
        stack.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Opacity = 0.65,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        Grid.SetColumn(stack, column);
        return stack;
    }

    private void BillingMonthPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingPeriod || BillingMonthPicker.SelectedItem is not string month) return;
        var date = DateTime.ParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        _period = new ElectricityPeriod(_period.Scale, date);
        _ = LoadBillingAsync();
    }

    private void ScalePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingPeriod || ScalePicker.SelectedIndex < 0) return;
        _period = new ElectricityPeriod((ElectricityScale)ScalePicker.SelectedIndex, _period.Anchor);
        _ = LoadBillingAsync();
    }

    private void PreviousPeriod_Click(object sender, RoutedEventArgs e)
    {
        _period = _period.Shifted(-1);
        _ = LoadBillingAsync();
    }

    private void NextPeriod_Click(object sender, RoutedEventArgs e)
    {
        var next = _period.Shifted(1);
        if (next.Start > DateTime.Now.Date) return;
        _period = next;
        _ = LoadBillingAsync();
    }

    private void StatisticsTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChartCard is null || BillingCardsHost is null) return;
        var details = StatisticsTabs.SelectedIndex == 1;
        ChartCard.Visibility = details ? Visibility.Collapsed : Visibility.Visible;
        BillingCardsHost.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RefreshBillingButton_Click(object sender, RoutedEventArgs e)
    {
        _billCache.Clear();
        _dailyCache.Clear();
        await LoadBillingAsync();
    }

    private async Task LoadBillingAsync()
    {
        if (_record is null || _pageLifetime.IsCancellationRequested) return;
        _billingRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_pageLifetime.Token);
        _billingRequest = request;
        var token = request.Token;
        var record = _record;
        var period = _period;
        PeriodLabelText.Text = period.Label;
        StatusText.Text = "正在读取" + period.Label + "…";
        BillingErrorBar.IsOpen = false;
        BillingCardsHost.Children.Clear();
        var meters = record.Meters.Select(m => new ElectricityMeter(m.Id, m.Name)).ToList();
        var readings = meters.ToDictionary(m => m.Id, _ => new List<ElectricityDailyUsage>());
        UsageChart.SetData(period, meters, readings);
        var failures = new List<string>();
        var dailyMode = period.Scale != ElectricityScale.Year;
        var months = period.MonthsThrough(DateTime.Now);
        var jobs = new List<Task>();
        foreach (var month in months)
        foreach (var meter in meters)
        {
            jobs.Add(LoadOneAsync(meter, month, false));
            if (dailyMode) jobs.Add(LoadOneAsync(meter, month, true));
        }
        try
        {
            await Task.WhenAll(jobs);
            token.ThrowIfCancellationRequested();
            // Sort by date, not completion order. Yearly series use monthly bill
            // totals on month 1, as ElectricityRepository.readings does in Dart.
            foreach (var series in readings.Values) series.Sort((a, b) => a.Date.CompareTo(b.Date));
            UsageChart.SetData(period, meters, readings);
            BillingErrorBar.IsOpen = failures.Count > 0;
            BillingErrorBar.Message = string.Join("\n", failures);
            var hasValues = readings.Values.SelectMany(v => v).Any(r => r.Kwh is not null || r.Amount is not null);
            StatusText.Text = failures.Count > 0 ? $"{failures.Count} 项读取失败，可点刷新重试。" :
                hasValues ? "账单与用电统计已更新。" : "该时段暂无用电记录。";
        }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(_billingRequest, request)) _billingRequest = null; }

        async Task LoadOneAsync(ElectricityMeter meter, string month, bool daily)
        {
            var acquired = false;
            try
            {
                await _querySlots.WaitAsync(token);
                acquired = true;
                token.ThrowIfCancellationRequested();
                var key = meter.Id + ":" + month;
                if (daily)
                {
                    List<ElectricityDailyUsage> values;
                    if (_dailyCache.TryGetValue(key, out var cache) && DateTimeOffset.UtcNow - cache.At < TimeSpan.FromMinutes(5)) values = cache.Value;
                    else
                    {
                        values = await _service.QueryDailyAsync(meter.Id, month, token);
                        token.ThrowIfCancellationRequested();
                        _dailyCache[key] = (DateTimeOffset.UtcNow, values);
                    }
                    readings[meter.Id].AddRange(values.Where(r => r.Date.Date >= period.Start.Date && r.Date.Date < period.End.Date));
                    var stack = new StackPanel { Spacing = 4 };
                    stack.Children.Add(new TextBlock { Text = $"{month} · {meter.Name ?? meter.Id} · 每日明细", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    stack.Children.Add(new TextBlock { Text = string.Join("\n", values.OrderByDescending(v => v.Date).Select(v => $"{v.Date:MM-dd}　{v.Kwh ?? "—"} 度　{v.Amount ?? "—"} 元")), TextWrapping = TextWrapping.Wrap });
                    BillingCardsHost.Children.Add(WrapCard(stack));
                }
                else
                {
                    ElectricityBill bill;
                    if (_billCache.TryGetValue(key, out var cache) && DateTimeOffset.UtcNow - cache.At < TimeSpan.FromMinutes(5)) bill = cache.Value;
                    else
                    {
                        bill = await _service.QueryBillAsync(meter.Id, month, token);
                        token.ThrowIfCancellationRequested();
                        _billCache[key] = (DateTimeOffset.UtcNow, bill);
                    }
                    if (!dailyMode) readings[meter.Id].Add(new ElectricityDailyUsage(DateTime.ParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), bill.Kwh, bill.Amount));
                    var stack = new StackPanel { Spacing = 4 };
                    stack.Children.Add(new TextBlock { Text = $"{month} · {meter.Name ?? meter.Id} · 月账单", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    stack.Children.Add(new TextBlock { Text = $"上月读数 {bill.Start ?? "—"} → 本月读数 {bill.End ?? "—"} · 用电 {bill.Kwh ?? "—"} 度 · 金额 {bill.Amount ?? "—"} 元", TextWrapping = TextWrapping.Wrap });
                    BillingCardsHost.Children.Add(WrapCard(stack));
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) failures.Add($"{month} · {meter.Name ?? meter.Id} · {(daily ? "日用量" : "月账单")}：{error.Message}");
            }
            finally { if (acquired) _querySlots.Release(); }
        }
    }

    private FrameworkElement WrapCard(StackPanel stack)
    {
        return new Border
        {
            Background = Application.Current.Resources.TryGetValue(
                "CardBackgroundFillColorDefaultBrush", out var brush) &&
                brush is Microsoft.UI.Xaml.Media.Brush background
                ? background
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderBrush = Application.Current.Resources.TryGetValue(
                "CardStrokeColorDefaultBrush", out var stroke) &&
                stroke is Microsoft.UI.Xaml.Media.Brush strokeBrush
                ? strokeBrush
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = stack,
        };
    }

    private void SelectorGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (RoomPicker is null) return;
        var compact = e.NewSize.Width < 650;
        for (var i = 0; i < SelectorGrid.ColumnDefinitions.Count; i++)
            SelectorGrid.ColumnDefinitions[i].Width = i < (compact ? 2 : 4)
                ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(FloorPicker, compact ? 1 : 0);
        Grid.SetColumn(FloorPicker, compact ? 0 : 2);
        Grid.SetRow(RoomPicker, compact ? 1 : 0);
        Grid.SetColumn(RoomPicker, compact ? 1 : 3);
    }

    private void SetBusy(bool busy)
    {
        ChangeRoomButton.IsEnabled = true;
        ResolveButton.IsEnabled = !busy && _room is not null;
        BalanceButton.IsEnabled = !busy;
        GroupPicker.IsEnabled = !busy;
        BuildingPicker.IsEnabled = !busy;
        FloorPicker.IsEnabled = !busy;
        RoomPicker.IsEnabled = !busy;
        BillingMonthPicker.IsEnabled = true;
    }
}
