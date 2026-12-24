// Synthetic schedule fixtures only; course, teacher and room labels are fictional.
using MyChu_WinUI.Features.AcademicSchedule;
using MyChu_WinUI.Features.CourseRecord;

var count = 0;
void Check(bool actual, string name) { if (!actual) throw new Exception("FAIL " + name); count++; }
Check(PersonalScheduleRules.CanSave("高等数学", 1, 1, 2, 26), "valid save");
Check(!PersonalScheduleRules.CanSave("", 1, 1, 2, 26), "blank name rejected");
Check(!PersonalScheduleRules.CanSave("   ", 1, 1, 2, 26), "whitespace rejected");
Check(!PersonalScheduleRules.CanSave("课", 0, 1, 2, 26), "weekday 0 rejected");
Check(!PersonalScheduleRules.CanSave("课", 8, 1, 2, 26), "weekday 8 rejected");
Check(!PersonalScheduleRules.CanSave("课", 1, 3, 2, 26), "end before start rejected");
Check(!PersonalScheduleRules.CanSave("课", 1, 1, 27, 26), "period beyond maxWeek rejected");
Check(PersonalScheduleRules.Overlaps(1, 1, 2, 1, 2, 3), "same period overlaps");
Check(PersonalScheduleRules.Overlaps(1, 1, 2, 1, 2, 3) == PersonalScheduleRules.Overlaps(1, 2, 3, 1, 1, 2), "overlap symmetric");
Check(!PersonalScheduleRules.Overlaps(1, 1, 2, 1, 3, 4), "adjacent periods do not overlap");
Check(!PersonalScheduleRules.Overlaps(1, 1, 2, 2, 1, 2), "different weekdays never overlap");
Check(PersonalScheduleRules.CoversWeek([], 5), "empty weeks covers all");
Check(PersonalScheduleRules.CoversWeek([1, 3, 5], 3), "week listed");
Check(!PersonalScheduleRules.CoversWeek([1, 3, 5], 4), "week missing");
var entry = new PersonalScheduleEntry { SourceId = "remote-1", CourseName = "旧名", Weekday = 3, StartPeriod = 5, EndPeriod = 6, Weeks = [4, 5] };
var edited = entry.With(new CourseName("新名"), new Teacher("合成教师1"), new Location("合成教室A001"));
Check(edited.SourceId == "remote-1" && edited.CourseName == "新名" && edited.Teacher == "合成教师1" && edited.Location == "合成教室A001" && edited.Weekday == 3 && edited.StartPeriod == 5, "edit preserves schedule identity");
Console.WriteLine($"PERSONAL SCHEDULE RULES: {count} passed");

// 课表导出（对照原版 buildIcs）
var exportSchedule = new AcademicSchedule
{
    SemesterId = "term1",
    SemesterLabel = "2026-2027学年1学期",
    MaxWeek = 2,
    Entries =
    [
        new AcademicScheduleEntry("remote-1", "", "WM3301", "合成课程,测试;A", "合成教师1", "合成教室A001", 1, 1, 2, "", [1], []),
        new AcademicScheduleEntry("remote-2", "", "WM3302", "合成课程2", "合成教师2", "合成教室A002", 2, 5, 6, "", [2], []),
    ],
};
var ics = AcademicScheduleExportService.BuildIcs(exportSchedule, new DateTime(2026, 12, 23, 18, 34, 19, DateTimeKind.Utc));
Check(ics.StartsWith("BEGIN:VCALENDAR\r\n"), "ics header");
Check(ics.EndsWith("END:VCALENDAR\r\n"), "ics footer");
Check(ics.Contains("X-WR-CALNAME:2026-2027学年1学期"), "calendar name");
Check(ics.Contains("DTSTART:20260831T003000Z"), "week1 monday period1 east8->utc");
Check(ics.Contains("DTEND:20260831T020500Z"), "week1 monday period2 end");
Check(ics.Contains("DTSTART:20260908T060000Z"), "week2 tuesday period5 start");
Check(ics.Contains("DTSTART:20260908T073500Z") == false, "no duplicate week2 event");
Check(ics.Contains("DTEND:20260908T073500Z"), "week2 tuesday period6 end");
Check(ics.Split("BEGIN:VEVENT").Length - 1 == 2, "two occurrences");
Check(ics.Contains("SUMMARY:合成课程\\,测试\\;A"), "escaped summary");
var unfoldedIcs = ics.Replace("\r\n ", "");
Check(unfoldedIcs.Contains("DESCRIPTION:") && unfoldedIcs.Contains("教师：合成教师1") && unfoldedIcs.Contains("地点：合成教室A001") && unfoldedIcs.Contains("第1周 · 第1-2节"), "description fields");
Check(ics.Split('\n').All(line => System.Text.Encoding.UTF8.GetByteCount(line.TrimEnd('\r')) <= 75), "rfc5545 75-octet folding");
Check(AcademicScheduleExportService.ExportBaseName(exportSchedule) == "MyCHU-2026-2027学年1学期-全部周", "export base name");
var badSchedule = new AcademicSchedule { SemesterLabel = "未知学期", MaxWeek = 1, Entries = exportSchedule.Entries };
try
{
    AcademicScheduleExportService.BuildIcs(badSchedule);
    Check(false, "unknown term should throw");
}
catch (AcademicScheduleExportException ex)
{
    Check(ex.Message == "课表尚未加载完成，请稍后重试。", "unknown term message");
}
Console.WriteLine($"SCHEDULE EXPORT: {count} checks passed");

// 同格合并 / 冲突分组（对照原版 mergeScheduleEntries / groupScheduleEntriesByOverlap）
var merged = ScheduleGrouping.Merge(
[
    new AcademicScheduleEntry("r1", "", "WM1", "课程A", "张", "一教", 2, 5, 6, "1-8周", [1, 2, 3, 4, 5, 6, 7, 8], []),
    new AcademicScheduleEntry("r2", "", "WM1", "课程A", "张", "二教", 2, 5, 6, "9-16周", [9, 10, 11, 12, 13, 14, 15, 16], []),
    new AcademicScheduleEntry("r3", "", "WM2", "课程B", "李", "三教", 2, 5, 6, "1-16周", [1, 2, 3], [1]),
]);
Check(merged.Count == 2, "merge same course/day/period");
var mergedA = merged.First(item => item.CourseCode == "WM1");
Check(mergedA.Weeks.Count == 16 && mergedA.Weeks[0] == 1 && mergedA.Weeks[^1] == 16, "merged weeks union");
Check(mergedA.Location == "一教 / 二教" && mergedA.WeeksText == "1-8周、9-16周", "merged location/weeksText");
var conflictGroups = ScheduleGrouping.GroupByOverlap(merged);
Check(conflictGroups.Count == 1 && conflictGroups[0].Entries.Count == 2 &&
      conflictGroups[0].StartPeriod == 5 && conflictGroups[0].EndPeriod == 6, "conflict group same cell");
var clusterGroups = ScheduleGrouping.GroupByOverlap(
[
    new AcademicScheduleEntry("a", "", "C1", "A", "", "", 1, 1, 2, "", [1], []),
    new AcademicScheduleEntry("b", "", "C2", "B", "", "", 1, 2, 3, "", [1], []),
    new AcademicScheduleEntry("c", "", "C3", "C", "", "", 1, 5, 6, "", [1], []),
]);
Check(clusterGroups.Count == 2 && clusterGroups[0].StartPeriod == 1 && clusterGroups[0].EndPeriod == 3 &&
      clusterGroups[0].Entries.Count == 2, "overlap cluster union");
Check(clusterGroups[1].StartPeriod == 5 && clusterGroups[1].Entries.Count == 1, "separate cluster");
var groupKey = ScheduleGrouping.GroupKey(conflictGroups[0]);
Check(groupKey.StartsWith("2|5|6|") && ScheduleGrouping.GroupKey(conflictGroups[0]) == groupKey, "stable conflict group key");
Console.WriteLine($"SCHEDULE GROUPING: {count} checks passed");

// 学期缓存键（对照按学期存储）
Check(ScheduleStore.SemesterKey("262") == "262", "semester key plain");
Check(ScheduleStore.SemesterKey(" 262 ") == "262", "semester key trimmed");
Check(ScheduleStore.SemesterKey("") == "default", "semester key empty");
Check(ScheduleStore.SemesterKey("2026-2027学年1学期") == "2026-2027学年1学期", "semester key chinese");
Check(ScheduleStore.SemesterKey("a/b:c") == "a_b_c", "semester key sanitized");
Console.WriteLine($"SCHEDULE STORE KEY: {count} checks passed");

// 课程记录键与标签（对照 CourseRecordLocation / 标签解析）
var codeEntry = new AcademicScheduleEntry("r", "", "WM3301", "合成课程3", "合成教师3", "", 1, 1, 2, "", [1], []);
var nameEntry = new AcademicScheduleEntry("r", "", "", "合成课程4", "合成教师4", "", 5, 3, 4, "", [1], []);
Check(CourseRecordStore.CourseKeyFor("262", codeEntry) == "262|wm3301", "course key uses code");
Check(CourseRecordStore.CourseKeyFor("262", nameEntry) == "262|合成课程4|合成教师4", "course key falls back to name|teacher");
Check(CourseRecordStore.DayKey(new DateOnly(2026, 12, 25)) == "2026-12-25", "day key format");
Check(CourseRecordStore.NormalizeTags(" 网球 , #要点;网球、").SequenceEqual(["网球", "要点"]), "tags normalized/deduped");
var arrangementSources = ScheduleGrouping.DistinctSources(
[
    new AcademicScheduleEntry("a", "", "C1", "课", "张", "一教", 2, 5, 6, "1-8周", [1, 2, 3, 4, 5, 6, 7, 8], []),
    new AcademicScheduleEntry("b", "", "C1", "课", "张", "一教", 2, 5, 6, "9-16周", [9, 10, 11, 12, 13, 14, 15, 16], []),
    new AcademicScheduleEntry("c", "", "C1", "课", "李", "二教", 2, 5, 6, "1-16周", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16], []),
    new AcademicScheduleEntry("d", "", "C2", "别课", "王", "三教", 2, 5, 6, "1-16周", [1], []),
], new AcademicScheduleEntry("x", "", "C1", "课", "张", "一教", 2, 5, 6, "1-8周", [1], []));
Check(arrangementSources.Count == 3, "teaching arrangements distinct sources");
Check(arrangementSources[0] == ("张", "1-8周", "一教") && arrangementSources[2].Teacher == "李",
    "teaching arrangements content");
Console.WriteLine($"COURSE RECORD: {count} checks passed");
