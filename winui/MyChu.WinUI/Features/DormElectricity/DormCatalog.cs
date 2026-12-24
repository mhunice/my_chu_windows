using System.Text.Json;

namespace MyChu_WinUI.Features.DormElectricity;

public sealed record DormRoom(string Id, string Name)
{
    public bool Selectable => !Name.Contains("充值前请确认", StringComparison.Ordinal);
}

public sealed record DormFloor(string Id, string Name, List<DormRoom> Rooms);

public sealed record DormBuilding(
    string Id,
    string Name,
    string Group,
    string Area,
    List<DormFloor> Floors);

public sealed record DormGroup(string Code, string Area, string Status)
{
    public string DisplayName => Status == "mixed" ? "其他区域" : Area;
    public int Priority => Status switch
    {
        "verified" => 0,
        "mixed" => 2,
        _ => 1,
    };
}

public sealed record DormCatalog(List<DormBuilding> Buildings, List<DormGroup> Groups)
{
    private const string TreePath = "Assets/Dorm/changan_tree.json";
    private const string ProfilePath = "Assets/Dorm/changan.json";

    public static async Task<DormCatalog> LoadAsync()
    {
        var baseDirectory = AppContext.BaseDirectory;
        var tree = await File.ReadAllTextAsync(Path.Combine(baseDirectory, TreePath));
        var profile = await File.ReadAllTextAsync(Path.Combine(baseDirectory, ProfilePath));
        return Decode(tree, profile);
    }

    public static DormCatalog Decode(string treeJson, string profileJson)
    {
        using var tree = JsonDocument.Parse(treeJson);
        var buildings = new List<DormBuilding>();
        foreach (var building in tree.RootElement.GetProperty("buildings").EnumerateArray())
        {
            var floors = new List<DormFloor>();
            foreach (var floor in building.GetProperty("floors").EnumerateArray())
            {
                var rooms = new List<DormRoom>();
                foreach (var room in floor.GetProperty("rooms").EnumerateArray())
                {
                    rooms.Add(new DormRoom(
                        room.GetProperty("id").GetString() ?? string.Empty,
                        room.GetProperty("name").GetString() ?? string.Empty));
                }
                floors.Add(new DormFloor(
                    floor.GetProperty("id").GetString() ?? string.Empty,
                    floor.GetProperty("name").GetString() ?? string.Empty,
                    rooms));
            }
            buildings.Add(new DormBuilding(
                building.GetProperty("id").GetString() ?? string.Empty,
                building.GetProperty("name").GetString() ?? string.Empty,
                building.GetProperty("group").GetString() ?? string.Empty,
                building.GetProperty("group_area").GetString() ?? string.Empty,
                floors));
        }

        using var profile = JsonDocument.Parse(profileJson);
        var groups = new List<DormGroup>();
        foreach (var group in profile.RootElement.GetProperty("groups").EnumerateArray())
        {
            groups.Add(new DormGroup(
                group.GetProperty("code").GetString() ?? string.Empty,
                group.GetProperty("area").GetString() ?? string.Empty,
                group.GetProperty("status").GetString() ?? string.Empty));
        }
        groups.Sort((left, right) =>
        {
            var priority = left.Priority.CompareTo(right.Priority);
            return priority != 0 ? priority : string.CompareOrdinal(left.Code, right.Code);
        });
        return new DormCatalog(buildings, groups);
    }
}
