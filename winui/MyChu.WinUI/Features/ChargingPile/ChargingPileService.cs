using System.Net.Http;
using System.Text.Json;

namespace MyChu_WinUI.Features.ChargingPile;

/// <summary>
/// Port of the public charging-pile data path. The upstream worker exposes the
/// catalog and a whole-campus snapshot without authentication; no campus
/// session is involved here.
/// </summary>
public sealed class ChargingPileService
{
    private static readonly HttpClient Http = new()
    {
        BaseAddress = new Uri("https://chd-charge.pages.dev/"),
        Timeout = TimeSpan.FromSeconds(15),
    };

    private const string CatalogPath = "catalog.json";
    private const string SnapshotPath = "api/snap?area=all";

    public async Task<ChargingPileLoadResult> LoadAsync()
    {
        using var requestCts = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var catalogTask = TryLoadCatalogAsync(requestCts.Token);
        var snapshotTask = LoadSnapshotAsync(requestCts.Token);

        var snapshot = await snapshotTask;
        var catalog = await catalogTask;

        var deviceById = catalog.Devices
            .GroupBy(device => device.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var snapshotByKey = snapshot.Areas
            .GroupBy(area => area.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var catalogAreasByKey = catalog.Areas
            .GroupBy(area => area.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var devicesByArea = catalog.Devices
            .GroupBy(device => device.Area, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.ToList(),
                StringComparer.Ordinal);

        var areas = new List<ChargingPileAreaView>();
        var handled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var live in snapshot.Areas)
        {
            handled.Add(live.Key);
            catalogAreasByKey.TryGetValue(live.Key, out var definition);
            devicesByArea.TryGetValue(live.Key, out var devices);

            var deviceViews = new List<ChargingPileDeviceView>();
            foreach (var device in devices ?? [])
            {
                if (live.Devices.TryGetValue(device.Id, out var state))
                {
                    ComputePortTotals(device, state.Ports, out var freePorts, out var deviceTotal);
                    deviceViews.Add(new ChargingPileDeviceView(
                        device.Code,
                        device.Name,
                        state.Ports,
                        freePorts,
                        deviceTotal));
                }
                else
                {
                    deviceViews.Add(new ChargingPileDeviceView(
                        device.Code,
                        device.Name,
                        string.Empty,
                        -1,
                        device.Ports));
                }
            }

            var total = live.Total > 0
                ? live.Total
                : deviceViews.Where(device => device.TotalPorts > 0)
                    .Sum(device => device.TotalPorts);
            var free = live.Free >= 0 ? live.Free : -1;
            if (total == 0)
            {
                total = devices?.Sum(device => device.Ports) ?? 0;
            }

            areas.Add(new ChargingPileAreaView(
                live.Key,
                string.IsNullOrWhiteSpace(live.Name)
                    ? definition?.Name ?? live.Key
                    : live.Name,
                definition?.Location ?? string.Empty,
                free,
                total,
                definition?.ExpectedDevices ?? devices?.Count ?? 0,
                live.SampledAt,
                deviceViews,
                live.Degraded));
        }

        // Areas the snapshot omitted: keep them visible as unknown instead of
        // silently dropping devices from the catalog.
        foreach (var definition in catalog.Areas)
        {
            if (handled.Contains(definition.Key)) continue;
            var devices = devicesByArea.TryGetValue(definition.Key, out var list)
                ? list
                : [];
            areas.Add(new ChargingPileAreaView(
                definition.Key,
                definition.Name,
                definition.Location,
                -1,
                0,
                definition.ExpectedDevices,
                null,
                devices
                    .Select(device => new ChargingPileDeviceView(
                        device.Code,
                        device.Name,
                        string.Empty,
                        -1,
                        device.Ports))
                    .ToList(),
                true));
        }

        var totalFree = areas.Where(area => !area.Degraded && area.Free >= 0)
            .Sum(area => area.Free);
        var totalPorts = areas.Where(area => area.Total > 0)
            .Sum(area => area.Total);

        return new ChargingPileLoadResult(
            areas,
            totalFree,
            totalPorts,
            DateTimeOffset.Now);
    }

    private static async Task<ChargingPileCatalog> TryLoadCatalogAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            var json = await Http.GetStringAsync(CatalogPath, cancellationToken);
            return ParseCatalog(json);
        }
        catch
        {
            // The live snapshot still carries area names and estimates. A
            // catalog outage degrades device labels, not the whole page.
            return new ChargingPileCatalog([], []);
        }
    }

    private static async Task<ChargingPileSnapshot> LoadSnapshotAsync(
        CancellationToken cancellationToken)
    {
        var json = await Http.GetStringAsync(SnapshotPath, cancellationToken);
        return ParseSnapshot(json);
    }

    private static ChargingPileCatalog ParseCatalog(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("充电桩目录格式无效");
        }

        var areas = new List<ChargingPileArea>();
        if (root.TryGetProperty("areas", out var rawAreas) &&
            rawAreas.ValueKind == JsonValueKind.Array)
        {
            foreach (var raw in rawAreas.EnumerateArray())
            {
                if (raw.ValueKind != JsonValueKind.Object) continue;
                var key = ReadString(raw, "key");
                var name = ReadString(raw, "name");
                if (string.IsNullOrEmpty(key)) continue;
                areas.Add(new ChargingPileArea(
                    key,
                    string.IsNullOrEmpty(name) ? key : name,
                    ReadString(raw, "location"),
                    ReadInt(raw, "count", 0)));
            }
        }

        var devices = new List<ChargingPileDevice>();
        if (root.TryGetProperty("devices", out var rawDevices) &&
            rawDevices.ValueKind == JsonValueKind.Array)
        {
            foreach (var raw in rawDevices.EnumerateArray())
            {
                if (raw.ValueKind != JsonValueKind.Object) continue;
                var id = ReadString(raw, "id");
                if (string.IsNullOrEmpty(id)) continue;
                devices.Add(new ChargingPileDevice(
                    id,
                    ReadString(raw, "code"),
                    ReadString(raw, "name"),
                    ReadString(raw, "area"),
                    ReadString(raw, "location"),
                    ReadInt(raw, "ports", 4)));
            }
        }

        return new ChargingPileCatalog(areas, devices);
    }

    private static ChargingPileSnapshot ParseSnapshot(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("areas", out var rawAreas) ||
            rawAreas.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("充电桩快照格式无效");
        }

        var ok = root.TryGetProperty("ok", out var okElement) &&
                 okElement.ValueKind == JsonValueKind.True;
        var areas = new List<ChargingPileSnapshotArea>();
        foreach (var raw in rawAreas.EnumerateArray())
        {
            if (raw.ValueKind != JsonValueKind.Object) continue;
            var key = ReadString(raw, "key");
            if (string.IsNullOrEmpty(key)) continue;
            var name = ReadString(raw, "name");

            if (!raw.TryGetProperty("snapshot", out var snapshot) ||
                snapshot.ValueKind != JsonValueKind.Object)
            {
                areas.Add(new ChargingPileSnapshotArea(
                    key,
                    string.IsNullOrEmpty(name) ? key : name,
                    -1,
                    0,
                    null,
                    new Dictionary<string, ChargingPileDeviceState>(),
                    true));
                continue;
            }

            var free = ReadInt(snapshot, "free", -1);
            var total = ReadInt(snapshot, "total", 0);
            var at = ReadLong(snapshot, "at");
            DateTimeOffset? sampledAt = at > 0
                ? DateTimeOffset.FromUnixTimeSeconds(at)
                : null;

            var devices = new Dictionary<string, ChargingPileDeviceState>(
                StringComparer.Ordinal);
            if (snapshot.TryGetProperty("devices", out var rawDevices) &&
                rawDevices.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in rawDevices.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.Object) continue;
                    var ports = ReadString(property.Value, "p");
                    if (ports.Length == 0 || ports.Length > 20) continue;
                    var freePorts = ports.Count(character => character == '0');
                    devices[property.Name] = new ChargingPileDeviceState(
                        ports,
                        freePorts);
                }
            }

            if (total <= 0)
            {
                total = devices.Values.Sum(device => device.Ports.Length);
            }
            if (free < 0 && devices.Count > 0)
            {
                free = devices.Values.Sum(device => device.Free);
            }

            areas.Add(new ChargingPileSnapshotArea(
                key,
                string.IsNullOrEmpty(name) ? key : name,
                free,
                total,
                sampledAt,
                devices,
                Degraded: devices.Count == 0));
        }

        if (areas.Count == 0 || (!ok && areas.All(area => area.Degraded)))
        {
            throw new InvalidOperationException("充电桩快照暂不可用");
        }
        return new ChargingPileSnapshot(areas);
    }

    private static void ComputePortTotals(
        ChargingPileDevice device,
        string ports,
        out int freePorts,
        out int totalPorts)
    {
        totalPorts = ports.Length;
        freePorts = ports.Count(character => character == '0');
        if (totalPorts == 0)
        {
            totalPorts = device.Ports;
            freePorts = -1;
            return;
        }
        if (device.Ports > totalPorts)
        {
            totalPorts = device.Ports;
        }
    }

    private static string ReadString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static int ReadInt(JsonElement element, string propertyName, int fallback)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return fallback;
        }
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt32(out var number)) return number;
            if (value.TryGetDouble(out var real)) return (int)Math.Round(real);
        }
        return fallback;
    }

    private static long ReadLong(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.Number)
        {
            return 0;
        }
        if (value.TryGetInt64(out var number)) return number;
        if (value.TryGetDouble(out var real)) return (long)Math.Round(real);
        return 0;
    }
}
