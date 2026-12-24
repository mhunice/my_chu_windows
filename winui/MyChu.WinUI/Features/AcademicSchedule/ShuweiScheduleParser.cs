using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>
/// Port of ShuweiScheduleParser. Converts the EAMS table0 JSON captured from
/// the authenticated page into MyCHU's flat schedule entry model.
/// </summary>
internal static class ShuweiScheduleParser
{
    private const string JsonPrefixMarker = "index.js');";

    public static AcademicSchedule Parse(
        string source,
        string semesterId = "",
        string semesterLabel = "")
    {
        var root = DecodeRoot(source);
        var rawActivities = root.TryGetProperty("activities", out var activities)
            ? activities
            : default;
        var slotCount = rawActivities.ValueKind == JsonValueKind.Array
            ? rawActivities.GetArrayLength()
            : 0;
        var unitCount = UnitCount(root, slotCount);
        return ParseActivityGrid(
            unitCount,
            rawActivities,
            semesterId,
            semesterLabel);
    }

    private static AcademicSchedule ParseActivityGrid(
        int unitCount,
        JsonElement rawActivities,
        string semesterId,
        string semesterLabel)
    {
        if (rawActivities.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("树维课表数据缺少课程活动");
        }
        if (unitCount < 1 || unitCount > 24)
        {
            throw new FormatException("树维课表节次数据无效");
        }

        var groups = new Dictionary<string, ScheduleGroup>(StringComparer.Ordinal);
        var index = 0;
        foreach (var rawCell in rawActivities.EnumerateArray())
        {
            var weekday = index / unitCount + 1;
            if (weekday > 7) break;
            var period = index % unitCount + 1;
            index++;

            if (rawCell.ValueKind != JsonValueKind.Array) continue;
            var seenInCell = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rawActivity in rawCell.EnumerateArray())
            {
                var activity = ParseActivity(rawActivity);
                if (activity is null) continue;
                var keys = GroupKey(weekday, activity);
                if (!seenInCell.Add(keys.Key)) continue;
                if (!groups.TryGetValue(keys.Key, out var group))
                {
                    group = new ScheduleGroup(weekday, activity);
                    groups[keys.Key] = group;
                }
                group.Periods.Add(period);
            }
        }

        if (groups.Count == 0)
        {
            return new AcademicSchedule
            {
                SemesterId = semesterId.Trim(),
                SemesterLabel = semesterLabel.Trim(),
                Entries = [],
                MaxWeek = 26,
                ImportedAt = DateTimeOffset.Now,
            };
        }

        var entries = new List<AcademicScheduleEntry>();
        foreach (var group in groups.Values)
        {
            entries.AddRange(group.ToEntries());
        }
        entries.Sort((left, right) =>
        {
            var byDay = left.Weekday.CompareTo(right.Weekday);
            if (byDay != 0) return byDay;
            var byPeriod = left.StartPeriod.CompareTo(right.StartPeriod);
            if (byPeriod != 0) return byPeriod;
            return string.CompareOrdinal(left.CourseSequence, right.CourseSequence);
        });

        var maxWeek = 26;
        foreach (var entry in entries)
        {
            var weekMax = 0;
            foreach (var week in entry.Weeks.Concat(entry.PracticeWeeks))
            {
                if (week > weekMax) weekMax = week;
            }
            if (weekMax > maxWeek) maxWeek = Math.Min(weekMax, 53);
        }

        return new AcademicSchedule
        {
            SemesterId = semesterId.Trim(),
            SemesterLabel = semesterLabel.Trim(),
            Entries = entries,
            MaxWeek = maxWeek,
            ImportedAt = DateTimeOffset.Now,
        };
    }

    private static JsonElement DecodeRoot(string source)
    {
        var normalized = source.Trim();
        var marker = normalized.IndexOf(JsonPrefixMarker, StringComparison.Ordinal);
        if (marker >= 0)
        {
            normalized = normalized[(marker + JsonPrefixMarker.Length)..];
        }
        if (normalized.Length == 0)
        {
            throw new FormatException("当前页面未检测到树维课表数据");
        }

        try
        {
            using var first = JsonDocument.Parse(normalized);
            if (first.RootElement.ValueKind == JsonValueKind.String)
            {
                var inner = first.RootElement.GetString() ?? string.Empty;
                using var second = JsonDocument.Parse(inner);
                if (second.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException("树维课表数据结构无效");
                }
                return second.RootElement.Clone();
            }
            if (first.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("树维课表数据结构无效");
            }
            return first.RootElement.Clone();
        }
        catch (JsonException error)
        {
            throw new FormatException("树维课表数据格式无法识别", error);
        }
    }

    private static int UnitCount(JsonElement root, int slotCount)
    {
        var explicitCount = IntValue(root, "unitCount");
        if (explicitCount is > 0) return explicitCount.Value;
        if (slotCount > 0 && slotCount % 7 == 0) return slotCount / 7;
        var total = IntValue(root, "unitCounts");
        if (total is > 0 && total.Value % 7 == 0) return total.Value / 7;
        return 0;
    }

    private static ShuweiActivity? ParseActivity(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object) return null;
        var rawCourseName = StringValue(raw, "courseName").Trim();
        var courseId = StringValue(raw, "courseId").Trim();
        var lessonNo = StringValue(raw, "lessonNo").Trim();
        var courseSequence = string.IsNullOrEmpty(lessonNo) ? rawCourseName : lessonNo;
        if (rawCourseName.Length == 0 && courseSequence.Length == 0) return null;

        var identity = NormalizeCourseIdentity(rawCourseName, lessonNo, courseSequence);
        var weeks = ParseWeeks(StringValue(raw, "vaildWeeks"));
        var teacher = StringValue(raw, "teacherName").Trim();
        var location = StringValue(raw, "roomName").Trim();
        if (location.Length == 0)
        {
            location = StringValue(raw, "roomId").Trim();
        }
        var sourceId = SourceId(raw, courseSequence, courseId, rawCourseName, teacher, location, weeks);

        return new ShuweiActivity(
            sourceId,
            courseSequence,
            identity.Code,
            identity.Name,
            teacher,
            location,
            weeks,
            WeeksText(weeks));
    }

    private static (int Weekday, string Key) GroupKey(int weekday, ShuweiActivity activity)
    {
        var key = string.Join('\u0000',
            weekday.ToString(CultureInfo.InvariantCulture),
            activity.CourseSequence,
            activity.CourseCode,
            activity.CourseName,
            activity.Teacher,
            activity.Location,
            string.Join(',', activity.Weeks));
        return (weekday, key);
    }

    private static string SourceId(
        JsonElement data,
        string courseSequence,
        string courseId,
        string courseName,
        string teacher,
        string location,
        IReadOnlyList<int> weeks)
    {
        foreach (var field in new[] { "activityId", "arrangementId", "taskId", "lessonId", "id" })
        {
            var value = StringValue(data, field).Trim();
            if (value.Length > 0) return $"shuwei:{field}:{value}";
        }
        var sortedWeeks = weeks.OrderBy(week => week).ToArray();
        return "shuwei:fallback:" + JsonSerializer.Serialize(new object?[]
        {
            courseId, courseSequence, courseName, teacher, location, sortedWeeks,
        });
    }

    private static IReadOnlyList<int> ParseWeeks(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0) return [];
        if (Regex.IsMatch(value, "^[01]+$"))
        {
            var weeks = new List<int>();
            for (var index = 1; index < value.Length; index++)
            {
                if (value[index] == '1') weeks.Add(index);
            }
            return weeks;
        }

        var result = new SortedSet<int>();
        foreach (Match match in Regex.Matches(value, @"\d+"))
        {
            if (int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var week) &&
                week is > 0 and <= 53)
            {
                result.Add(week);
            }
        }
        return result.ToList();
    }

    private static string WeeksText(IReadOnlyList<int> weeks)
    {
        if (weeks.Count == 0) return string.Empty;
        var ranges = new List<string>();
        var start = weeks[0];
        var end = start;
        foreach (var week in weeks.Skip(1))
        {
            if (week == end + 1)
            {
                end = week;
                continue;
            }
            ranges.Add(start == end ? $"{start}周" : $"{start}-{end}周");
            start = week;
            end = week;
        }
        ranges.Add(start == end ? $"{start}周" : $"{start}-{end}周");
        return string.Join("、", ranges);
    }

    private static (string Name, string Code) NormalizeCourseIdentity(
        string courseName,
        string courseCode,
        string courseSequence)
    {
        var rawName = courseName.Trim();
        var rawCode = courseCode.Trim();
        var sequence = courseSequence.Trim();
        var knownCodes = new HashSet<string>(StringComparer.Ordinal);
        if (rawCode.Length > 0) knownCodes.Add(rawCode);
        if (sequence.Length > 0) knownCodes.Add(sequence);
        foreach (var value in new[] { rawCode, sequence })
        {
            var match = Regex.Match(value, @"^[^（）()]+[（(]([^（）()]+)[）)]$");
            if (match.Success)
            {
                var inner = match.Groups[1].Value.Trim();
                if (inner.Length > 0) knownCodes.Add(inner);
            }
        }

        string? suffix = null;
        int? suffixStart = null;
        var trailing = Regex.Match(rawName, @"\s*[（(]\s*([^（）()]+?)\s*[）)]\s*$");
        if (trailing.Success)
        {
            var candidate = trailing.Groups[1].Value.Trim();
            if (candidate.Length > 0 && knownCodes.Contains(candidate))
            {
                suffix = candidate;
                suffixStart = trailing.Index;
            }
        }

        var normalizedName = suffixStart is null
            ? rawName
            : rawName[..suffixStart.Value].Trim();
        var normalizedCode = rawCode;
        if (suffix is not null && sequence == suffix)
        {
            normalizedCode = sequence;
        }
        else if (normalizedCode.Length == 0 && suffix is not null)
        {
            normalizedCode = suffix;
        }
        else if (normalizedCode.Length == 0 && sequence.Length > 0 && sequence != rawName)
        {
            normalizedCode = sequence;
        }
        return (normalizedName, normalizedCode);
    }

    private static string StringValue(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)) return string.Empty;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };
    }

    private static int? IntValue(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt32(out var number)) return number;
            if (value.TryGetDouble(out var real)) return (int)Math.Round(real);
            return null;
        }
        if (value.ValueKind == JsonValueKind.String &&
            int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        return null;
    }

    private sealed record ShuweiActivity(
        string SourceId,
        string CourseSequence,
        string CourseCode,
        string CourseName,
        string Teacher,
        string Location,
        IReadOnlyList<int> Weeks,
        string WeeksText);

    private sealed class ScheduleGroup
    {
        public ScheduleGroup(int weekday, ShuweiActivity activity)
        {
            Weekday = weekday;
            Activity = activity;
        }

        public int Weekday { get; }
        public ShuweiActivity Activity { get; }
        public SortedSet<int> Periods { get; } = [];

        public IEnumerable<AcademicScheduleEntry> ToEntries()
        {
            if (Periods.Count == 0) yield break;
            var sorted = Periods.OrderBy(period => period).ToArray();
            var start = sorted[0];
            var end = start;
            var segmentIndex = 0;
            foreach (var period in sorted.Skip(1))
            {
                if (period == end + 1)
                {
                    end = period;
                    continue;
                }
                yield return Entry(start, end, segmentIndex++);
                start = period;
                end = period;
            }
            yield return Entry(start, end, segmentIndex);
        }

        private AcademicScheduleEntry Entry(int startPeriod, int endPeriod, int segmentIndex) =>
            new(
                $"{Activity.SourceId}:weekday:{Weekday}:segment:{segmentIndex}",
                Activity.CourseSequence,
                Activity.CourseCode,
                Activity.CourseName,
                Activity.Teacher,
                Activity.Location,
                Weekday,
                startPeriod,
                endPeriod,
                Activity.WeeksText,
                Activity.Weeks,
                []);
    }
}
