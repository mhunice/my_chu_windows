using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using MyChu_WinUI.Services;
using Windows.System;

namespace MyChu_WinUI.Features.CampusMap;

public sealed partial class MapPage : Page
{
    private sealed record CampusChoice(string Id, string DisplayName);

    private List<CampusChoice> _campuses = [];
    private string? _selectedCampusId;
    private bool _updatingCampus;
    private bool _mapReady;

    public MapPage()
    {
        InitializeComponent();
    }

    private void HeaderGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 720;
        if (compact)
        {
            HeaderTitleColumn.Width = GridLength.Auto;
            HeaderCampusColumn.Width = GridLength.Auto;
            HeaderSearchColumn.Width = new GridLength(1, GridUnitType.Star);
            HeaderStatusColumn.Width = GridLength.Auto;
            Grid.SetRow(TitlePanel, 0);
            Grid.SetColumn(TitlePanel, 0);
            Grid.SetColumnSpan(TitlePanel, 3);
            Grid.SetRow(CampusPicker, 1);
            Grid.SetColumn(CampusPicker, 0);
            Grid.SetRow(SearchBox, 1);
            Grid.SetColumn(SearchBox, 1);
            SearchBox.Width = double.NaN;
            Grid.SetRow(SearchStatusText, 1);
            Grid.SetColumn(SearchStatusText, 2);
        }
        else
        {
            HeaderTitleColumn.Width = new GridLength(1, GridUnitType.Star);
            HeaderCampusColumn.Width = GridLength.Auto;
            HeaderSearchColumn.Width = GridLength.Auto;
            HeaderStatusColumn.Width = GridLength.Auto;
            Grid.SetRow(TitlePanel, 0);
            Grid.SetColumn(TitlePanel, 0);
            Grid.SetColumnSpan(TitlePanel, 1);
            Grid.SetRow(CampusPicker, 0);
            Grid.SetColumn(CampusPicker, 1);
            Grid.SetRow(SearchBox, 0);
            Grid.SetColumn(SearchBox, 2);
            SearchBox.Width = 220;
            Grid.SetRow(SearchStatusText, 0);
            Grid.SetColumn(SearchStatusText, 3);
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string query && !string.IsNullOrWhiteSpace(query))
        {
            SearchBox.Text = query.Trim();
        }
        _ = InitializeMapAsync();
    }

    private async Task InitializeMapAsync()
    {
        LoadCampuses();
        if (_campuses.Count > 0)
        {
            _selectedCampusId = _campuses[0].Id;
            _updatingCampus = true;
            try
            {
                CampusPicker.ItemsSource = _campuses.Select(campus => campus.DisplayName).ToList();
                CampusPicker.SelectedIndex = 0;
            }
            finally
            {
                _updatingCampus = false;
            }
        }

        try
        {
            var core = await CampusWebViewBootstrap.EnsureAsync(MapWebView);
            var mapFolder = Path.Combine(AppContext.BaseDirectory, "Assets", "Map");
            core.SetVirtualHostNameToFolderMapping(
                "mychu-map.local",
                mapFolder,
                CoreWebView2HostResourceAccessKind.Allow);
            core.Navigate("https://mychu-map.local/index.html");
        }
        catch (Exception error)
        {
            StatusText.Text = "地图初始化失败：" + error.Message;
        }
    }

    private void LoadCampuses()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Map", "campuses.json");
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("campuses", out var campuses))
            {
                return;
            }
            foreach (var campus in campuses.EnumerateArray())
            {
                if (campus.TryGetProperty("enabled", out var enabled) &&
                    enabled.ValueKind == JsonValueKind.False)
                {
                    continue;
                }
                var id = campus.TryGetProperty("campus_id", out var idElement)
                    ? idElement.GetString()
                    : null;
                var name = campus.TryGetProperty("display_name", out var nameElement)
                    ? nameElement.GetString()
                    : null;
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                {
                    _campuses.Add(new CampusChoice(id, name));
                }
            }
        }
        catch (Exception error)
        {
            StatusText.Text = "校区数据读取失败：" + error.Message;
        }
    }

    private async void MapWebView_NavigationCompleted(
        WebView2 sender,
        CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            StatusText.Text = "地图页面加载失败：" + args.WebErrorStatus;
            return;
        }

        _mapReady = true;
        StatusText.Text = "校区楼宇与地点";
        await CallInitAsync();
        if (!string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            await LocateAsync(SearchBox.Text);
        }
    }

    private async void CampusPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingCampus || CampusPicker.SelectedIndex < 0 ||
            CampusPicker.SelectedIndex >= _campuses.Count)
        {
            return;
        }
        _selectedCampusId = _campuses[CampusPicker.SelectedIndex].Id;
        if (!_mapReady) return;
        await CallSetCampusAsync();
        if (!string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            await LocateAsync(SearchBox.Text);
        }
    }

    private async void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        if (!_mapReady) return;
        await LocateAsync(SearchBox.Text);
    }

    private async Task CallInitAsync()
    {
        if (MapWebView.CoreWebView2 is not { } core || string.IsNullOrWhiteSpace(_selectedCampusId))
        {
            return;
        }
        var id = JsonSerializer.Serialize(_selectedCampusId);
        try
        {
            await core.ExecuteScriptAsync(
                $"window.mychuMap ? window.mychuMap.init({id}) : false");
        }
        catch
        {
        }
    }

    private async Task CallSetCampusAsync()
    {
        if (MapWebView.CoreWebView2 is not { } core || string.IsNullOrWhiteSpace(_selectedCampusId))
        {
            return;
        }
        var id = JsonSerializer.Serialize(_selectedCampusId);
        try
        {
            await core.ExecuteScriptAsync(
                $"window.mychuMap ? window.mychuMap.setCampus({id}) : false");
        }
        catch
        {
        }
    }

    /// <summary>Resolve free text (e.g. a schedule location or a classroom code)
    /// into a place/classroom and focus it. Drives the same resolver as Flutter.</summary>
    private async Task LocateAsync(string query)
    {
        if (MapWebView.CoreWebView2 is not { } core) return;
        var encoded = JsonSerializer.Serialize(query);
        string raw;
        try
        {
            raw = await core.ExecuteScriptAsync(
                $"window.mychuMap ? window.mychuMap.locate({encoded}) : ''");
        }
        catch (Exception error)
        {
            SearchStatusText.Text = "定位失败：" + error.Message;
            return;
        }
        var json = DecodeString(raw);
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var status = root.TryGetProperty("status", out var statusElement)
                ? statusElement.GetString() ?? "unresolved"
                : "unresolved";
            var message = root.TryGetProperty("message", out var messageElement)
                ? messageElement.GetString() ?? string.Empty
                : string.Empty;
            SearchStatusText.Text = message;
            if (root.TryGetProperty("campusId", out var campusElement) &&
                campusElement.ValueKind == JsonValueKind.String)
            {
                SyncCampusPicker(campusElement.GetString());
            }
            if (status == "ambiguous" &&
                root.TryGetProperty("candidates", out var candidates) &&
                candidates.ValueKind == JsonValueKind.Array &&
                candidates.GetArrayLength() > 0)
            {
                await ShowCandidatesAsync(candidates);
            }
        }
        catch (JsonException)
        {
        }
    }

    private void SyncCampusPicker(string? campusId)
    {
        if (string.IsNullOrWhiteSpace(campusId) || campusId == _selectedCampusId) return;
        var index = _campuses.FindIndex(campus => campus.Id == campusId);
        if (index < 0) return;
        _updatingCampus = true;
        try
        {
            _selectedCampusId = campusId;
            CampusPicker.SelectedIndex = index;
        }
        finally
        {
            _updatingCampus = false;
        }
    }

    private async Task ShowCandidatesAsync(JsonElement candidates)
    {
        var options = new List<(string Label, string CampusId, string PlaceId)>();
        foreach (var candidate in candidates.EnumerateArray())
        {
            var label = candidate.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "";
            var campusId = candidate.TryGetProperty("campusId", out var c) ? c.GetString() ?? "" : "";
            var placeId = candidate.TryGetProperty("placeId", out var p) ? p.GetString() ?? "" : "";
            if (label.Length > 0 && campusId.Length > 0 && placeId.Length > 0)
                options.Add((label, campusId, placeId));
        }
        if (options.Count == 0) return;
        var list = new StackPanel { Spacing = 4 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "选择地点",
            Content = new ScrollViewer { Content = list, MaxHeight = 360 },
            CloseButtonText = "取消",
        };
        foreach (var option in options)
        {
            var button = new Button
            {
                Content = option.Label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            button.Click += async (_, _) =>
            {
                dialog.Hide();
                await SelectCandidateAsync(option.CampusId, option.PlaceId);
            };
            list.Children.Add(button);
        }
        await dialog.ShowAsync();
    }

    private async Task SelectCandidateAsync(string campusId, string placeId)
    {
        if (MapWebView.CoreWebView2 is not { } core) return;
        var script = $"window.mychuMap ? window.mychuMap.selectCandidate(" +
                     $"{JsonSerializer.Serialize(campusId)}, {JsonSerializer.Serialize(placeId)}) : ''";
        try
        {
            var raw = await core.ExecuteScriptAsync(script);
            var json = DecodeString(raw);
            if (string.IsNullOrWhiteSpace(json)) return;
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("message", out var message))
                SearchStatusText.Text = message.GetString() ?? string.Empty;
            if (document.RootElement.TryGetProperty("campusId", out var campus))
                SyncCampusPicker(campus.GetString());
        }
        catch
        {
        }
    }

    private static string? DecodeString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "null") return null;
        try
        {
            using var document = JsonDocument.Parse(raw);
            return document.RootElement.ValueKind == JsonValueKind.String
                ? document.RootElement.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }
}
