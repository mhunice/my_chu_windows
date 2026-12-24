using System.Globalization;

namespace MyChu_WinUI.Features.ChargingPile;

public sealed record ChargingPileArea(
    string Key,
    string Name,
    string Location,
    int ExpectedDevices);

public sealed record ChargingPileDevice(
    string Id,
    string Code,
    string Name,
    string Area,
    string Location,
    int Ports);

public sealed record ChargingPileCatalog(
    IReadOnlyList<ChargingPileArea> Areas,
    IReadOnlyList<ChargingPileDevice> Devices);

/// <summary>One device's live port states from /api/snap.</summary>
public sealed record ChargingPileDeviceState(string Ports, int Free);

/// <summary>One area's live snapshot, including per-device port strings.</summary>
public sealed record ChargingPileSnapshotArea(
    string Key,
    string Name,
    int Free,
    int Total,
    DateTimeOffset? SampledAt,
    IReadOnlyDictionary<string, ChargingPileDeviceState> Devices,
    bool Degraded);

public sealed record ChargingPileSnapshot(
    IReadOnlyList<ChargingPileSnapshotArea> Areas);

public sealed record ChargingPileDeviceView(
    string Code,
    string Name,
    string Ports,
    int FreePorts,
    int TotalPorts)
{
    public string FreeText => FreePorts < 0
        ? "未知"
        : $"{FreePorts} / {TotalPorts} 空闲";

    public string PortsText => string.IsNullOrEmpty(Ports) ? "未返回插座状态" : Ports;
}

public sealed record ChargingPileAreaView(
    string Key,
    string Name,
    string Location,
    int Free,
    int Total,
    int ExpectedDevices,
    DateTimeOffset? SampledAt,
    IReadOnlyList<ChargingPileDeviceView> Devices,
    bool Degraded)
{
    public string FreeText => Degraded || Total <= 0
        ? "状态未知"
        : $"{Free} 空闲 / {Total} 个插座";

    public string DevicesText => $"{Devices.Count} 台设备";

    public string SampleText
    {
        get
        {
            if (SampledAt is not { } at) return "暂无采样时间";
            return "采样于 " + at.ToLocalTime().ToString(
                "HH:mm",
                CultureInfo.InvariantCulture);
        }
    }
}

public sealed record ChargingPileLoadResult(
    IReadOnlyList<ChargingPileAreaView> Areas,
    int TotalFree,
    int TotalPorts,
    DateTimeOffset LoadedAt)
{
    public string Summary => TotalPorts <= 0
        ? "暂无可用状态"
        : $"全校 {TotalFree} 空闲 / {TotalPorts} 个插座";
}
