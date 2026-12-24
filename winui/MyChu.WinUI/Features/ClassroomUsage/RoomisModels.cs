using System.Globalization;
using System.Text.Json;

namespace MyChu_WinUI.Features.ClassroomUsage;

/// <summary>Ported from the Flutter classroom_usage_models.dart (no UI logic).</summary>
public enum RoomUsageStatus
{
    Free,
    Occupied,
    Unknown,
}

public enum RoomOccupancyEventType
{
    Timetable,
    Booking,
    Exam,
    Other,
}

public sealed record RoomLocationNode(
    string Id,
    string Name,
    string Level,
    IReadOnlyList<RoomLocationNode> Children)
{
    public RoomLocationNode? FindById(string targetId)
    {
        if (Id == targetId) return this;
        foreach (var child in Children)
        {
            var hit = child.FindById(targetId);
            if (hit is not null) return hit;
        }
        return null;
    }
}

public sealed record RoomUsageItem(
    string Id,
    string Name,
    string? CampusName,
    string? BuildingName,
    string Status,
    string? BeginTime,
    string? EndTime,
    string? Capacity)
{
    public RoomUsageStatus DisplayStatus
    {
        get
        {
            var normalized = (Status ?? string.Empty).ToLowerInvariant();
            if (normalized.Contains("free") || normalized.Contains("available") ||
                normalized.Contains("idle") || normalized.Contains("空闲") ||
                normalized.Contains("未使用") || normalized.Contains("未预约") ||
                normalized.Contains("可预约")) return RoomUsageStatus.Free;
            if (normalized.Contains("occupied") || normalized.Contains("booked") ||
                normalized.Contains("busy") || normalized.Contains("占用") ||
                normalized.Contains("使用中")) return RoomUsageStatus.Occupied;
            return RoomUsageStatus.Unknown;
        }
    }
}

public sealed record RoomUsageSearchPage(
    IReadOnlyList<RoomUsageItem> Items,
    int TotalCount,
    int PageIndex,
    int PageSize)
{
    public bool HasMore => PageSize > 0 && PageIndex * PageSize < TotalCount;
}

public sealed record RoomOccupancyEvent(
    string Id,
    string Title,
    string Date,
    DateTime StartTime,
    DateTime EndTime,
    RoomOccupancyEventType Type,
    int? BeginSlot,
    int? EndSlot,
    IReadOnlyList<string> Teachers,
    string? OrganizerName,
    string? DepartmentName)
{
    public string TimeRangeLabel => $"{StartTime:HH:mm}–{EndTime:HH:mm}";

    public string? SlotLabel
    {
        get
        {
            if (BeginSlot is not null && EndSlot is not null)
                return BeginSlot == EndSlot
                    ? $"第 {BeginSlot} 节"
                    : $"第 {BeginSlot}–{EndSlot} 节";
            if (BeginSlot is not null) return $"第 {BeginSlot} 节";
            return null;
        }
    }
}

public static class RoomisParser
{
    public static IReadOnlyList<RoomLocationNode> ParseLocations(string body)
    {
        var root = Decode(body);
        var raw = ExtractList(root);
        var result = new List<RoomLocationNode>();
        foreach (var item in raw.EnumerateArray())
            result.Add(ParseLocationNode(item));
        return result;
    }

    private static RoomLocationNode ParseLocationNode(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw new FormatException("位置节点格式异常");
        var id = StringField(json, "id") ?? StringField(json, "locationId");
        var name = (StringField(json, "name") ?? StringField(json, "buildingName") ?? StringField(json, "title"))?.Trim();
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name))
            throw new FormatException("位置节点缺少 id/name");
        var children = new List<RoomLocationNode>();
        if (json.TryGetProperty("children", out var rawChildren) && rawChildren.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in rawChildren.EnumerateArray())
                if (child.ValueKind == JsonValueKind.Object)
                    children.Add(ParseLocationNode(child));
        }
        var level = StringField(json, "level")?.Trim() ?? string.Empty;
        return new RoomLocationNode(id, name, level, children);
    }

    public static RoomUsageSearchPage ParseSearchPage(string body)
    {
        var root = Decode(body);
        var raw = ExtractList(root);
        var items = new List<RoomUsageItem>();
        foreach (var item in raw.EnumerateArray())
            items.Add(ParseRoomUsageItem(item));

        var totalCount = items.Count;
        var pageIndex = 1;
        var pageSize = items.Count;
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("pagination", out var pagination) &&
            pagination.ValueKind == JsonValueKind.Object)
        {
            totalCount = IntField(pagination, "totalCount") ?? totalCount;
            pageIndex = IntField(pagination, "pageIndex") ?? pageIndex;
            pageSize = IntField(pagination, "pageSize") ?? pageSize;
        }
        return new RoomUsageSearchPage(items, totalCount, pageIndex, pageSize);
    }

    private static RoomUsageItem ParseRoomUsageItem(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw new FormatException("教室条目格式异常");
        var id = StringField(json, "id") ?? StringField(json, "roomId") ?? StringField(json, "locationId");
        var name = (StringField(json, "name") ?? StringField(json, "roomName") ?? StringField(json, "title"))?.Trim();
        var status = StringField(json, "status") ?? string.Empty;
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name))
            throw new FormatException("教室条目缺少 id/name");

        string? campusFromLocation = null;
        string? buildingFromLocation = null;
        if (json.TryGetProperty("location", out var rawLocation) && rawLocation.ValueKind == JsonValueKind.Object)
        {
            var locationLevel = StringField(rawLocation, "level")?.Trim();
            var locationName = StringField(rawLocation, "name")?.Trim();
            string? parentName = null;
            if (rawLocation.TryGetProperty("parent", out var rawParent) && rawParent.ValueKind == JsonValueKind.Object)
                parentName = StringField(rawParent, "name")?.Trim();
            if (locationLevel == "LEVEL1")
            {
                campusFromLocation = locationName;
            }
            else
            {
                buildingFromLocation = locationName;
                campusFromLocation = parentName;
            }
        }

        return new RoomUsageItem(
            id,
            name,
            campusFromLocation ?? StringField(json, "campusName")?.Trim(),
            buildingFromLocation ?? StringField(json, "buildingName")?.Trim()
                ?? StringField(json, "locationName")?.Trim()
                ?? StringField(json, "level2Location")?.Trim(),
            status,
            StringField(json, "beginTime") ?? StringField(json, "startTime"),
            StringField(json, "endTime"),
            StringField(json, "capacity") ?? StringField(json, "num"));
    }

    public static IReadOnlyList<RoomOccupancyEvent> ParseOccupancyEvents(string body)
    {
        var root = Decode(body);
        var raw = ExtractList(root);
        var result = new List<RoomOccupancyEvent>();
        foreach (var item in raw.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new FormatException("教室占用记录格式异常");
            result.Add(ParseOccupancyEvent(item));
        }
        return result;
    }

    private static RoomOccupancyEvent ParseOccupancyEvent(JsonElement json)
    {
        var id = StringField(json, "id") ?? string.Empty;
        var rawTitle = StringField(json, "title")?.Trim();
        var rawStart = StringField(json, "start");
        var rawEnd = StringField(json, "end");
        if (rawStart is null || rawEnd is null)
            throw new FormatException("教室占用记录缺少起止时间");
        var startTime = ParseEast8DateTime(rawStart);
        var endTime = ParseEast8DateTime(rawEnd);
        var date = StringField(json, "date")?.Trim() ?? startTime.ToString("yyyy-MM-dd");

        var beginSlot = IntField(json, "beginSlot") ?? IntField(json, "slotOfDay");
        var endSlot = IntField(json, "endSlot") ?? beginSlot;

        var teachers = new List<string>();
        if (json.TryGetProperty("teachersName", out var rawTeachers) &&
            rawTeachers.ValueKind == JsonValueKind.Array)
        {
            foreach (var name in rawTeachers.EnumerateArray())
            {
                if (name.ValueKind != JsonValueKind.String) continue;
                var trimmed = name.GetString()?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && !teachers.Contains(trimmed))
                    teachers.Add(trimmed);
            }
        }
        else if (json.TryGetProperty("teachers", out var nestedTeachers) &&
                 nestedTeachers.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in nestedTeachers.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var name = StringField(item, "name")?.Trim();
                if (!string.IsNullOrEmpty(name) && !teachers.Contains(name))
                    teachers.Add(name);
            }
        }

        return new RoomOccupancyEvent(
            id,
            string.IsNullOrEmpty(rawTitle) ? "已占用" : rawTitle,
            date,
            startTime,
            endTime,
            ParseEventType(json),
            beginSlot,
            endSlot,
            teachers,
            StringField(json, "organizerName")?.Trim(),
            StringField(json, "departmentName")?.Trim());
    }

    private static RoomOccupancyEventType ParseEventType(JsonElement json)
    {
        var raw = (StringField(json, "eventType") ?? string.Empty).ToUpperInvariant();
        if (raw == "TIMETABLE" || IsTrue(json, "timetableEvent")) return RoomOccupancyEventType.Timetable;
        if (raw == "EXAM" || IsTrue(json, "examEvent")) return RoomOccupancyEventType.Exam;
        if (raw == "BOOKING" || IsTrue(json, "bookingEvent")) return RoomOccupancyEventType.Booking;
        return RoomOccupancyEventType.Other;
    }

    private static bool IsTrue(JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

    public static IReadOnlyList<RoomOccupancyEvent> MergeAdjacentRoomEvents(
        IReadOnlyList<RoomOccupancyEvent> events)
    {
        if (events.Count <= 1) return events;
        var sorted = events.OrderBy(e => e.StartTime).ThenBy(e => e.EndTime).ToList();
        var merged = new List<RoomOccupancyEvent> { sorted[0] };
        for (var i = 1; i < sorted.Count; i++)
        {
            var prev = merged[^1];
            var next = sorted[i];
            if (CanMergeEvents(prev, next))
            {
                var combinedTeachers = prev.Teachers.ToList();
                foreach (var teacher in next.Teachers)
                    if (!combinedTeachers.Contains(teacher)) combinedTeachers.Add(teacher);
                merged[^1] = prev with
                {
                    EndTime = next.EndTime > prev.EndTime ? next.EndTime : prev.EndTime,
                    BeginSlot = MinNullable(prev.BeginSlot, next.BeginSlot),
                    EndSlot = MaxNullable(prev.EndSlot, next.EndSlot),
                    Teachers = combinedTeachers,
                    OrganizerName = prev.OrganizerName ?? next.OrganizerName,
                    DepartmentName = prev.DepartmentName ?? next.DepartmentName,
                };
            }
            else
            {
                merged.Add(next);
            }
        }
        return merged;
    }

    private static bool CanMergeEvents(RoomOccupancyEvent prev, RoomOccupancyEvent next)
    {
        if (prev.Type != RoomOccupancyEventType.Timetable || next.Type != RoomOccupancyEventType.Timetable)
            return false;
        if (prev.Date != next.Date || prev.Title != next.Title) return false;
        if (!SameTeachers(prev, next)) return false;
        if (prev.EndSlot is not null && next.BeginSlot is not null && prev.BeginSlot is not null)
        {
            return next.BeginSlot >= prev.BeginSlot && next.BeginSlot <= prev.EndSlot + 1;
        }
        return next.StartTime >= prev.StartTime &&
               next.StartTime - prev.EndTime <= TimeSpan.FromMinutes(25);
    }

    private static bool SameTeachers(RoomOccupancyEvent a, RoomOccupancyEvent b)
    {
        if (a.Teachers.Count > 0 || b.Teachers.Count > 0)
        {
            if (a.Teachers.Count != b.Teachers.Count) return false;
            for (var i = 0; i < a.Teachers.Count; i++)
                if (a.Teachers[i] != b.Teachers[i]) return false;
            return true;
        }
        return a.OrganizerName == b.OrganizerName;
    }

    private static int? MinNullable(int? a, int? b) => a is null ? b : b is null ? a : (a < b ? a : b);
    private static int? MaxNullable(int? a, int? b) => a is null ? b : b is null ? a : (a > b ? a : b);

    private static DateTime ParseEast8DateTime(string raw)
    {
        // Dart: DateTime.parse(raw); if isUtc add 8h. DateTimeOffset.Parse keeps
        // the instant for Z/offset strings, so ToOffset(+08:00) gives the same
        // East-8 wall clock; offset-less strings are treated as local (+08:00).
        try
        {
            var parsed = DateTimeOffset.Parse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal);
            return parsed.ToOffset(TimeSpan.FromHours(8)).DateTime;
        }
        catch (FormatException)
        {
            throw new FormatException("教室占用记录时间格式异常");
        }
    }

    private static JsonElement Decode(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new FormatException("教室接口未返回 JSON");
        }
    }

    private static JsonElement ExtractList(JsonElement decoded)
    {
        if (decoded.ValueKind == JsonValueKind.Array) return decoded;
        if (decoded.ValueKind != JsonValueKind.Object)
            throw new FormatException("教室接口返回结构异常");
        if (decoded.TryGetProperty("data", out var data))
        {
            if (data.ValueKind == JsonValueKind.Array) return data;
            if (data.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in new[] { "list", "records", "rows", "items" })
                    if (data.TryGetProperty(key, out var nested) && nested.ValueKind == JsonValueKind.Array)
                        return nested;
            }
        }
        foreach (var key in new[] { "list", "records", "rows", "items" })
            if (decoded.TryGetProperty(key, out var top) && top.ValueKind == JsonValueKind.Array)
                return top;
        throw new FormatException("教室接口缺少 data 列表");
    }

    private static string? StringField(JsonElement json, string key)
    {
        if (!json.TryGetProperty(key, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() is { Length: > 0 } s ? s : null,
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static int? IntField(JsonElement json, string key)
    {
        if (!json.TryGetProperty(key, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out var n) ? n : null,
            JsonValueKind.String => int.TryParse(value.GetString(), out var n2) ? n2 : null,
            _ => null,
        };
    }
}
