// Synthetic test fixtures only; student IDs and schedule details are fictional.
using System.Text;
using MyChu_WinUI.Features.FriendSchedule;

var count = 0;
void Check(bool actual, string name)
{
    if (!actual) throw new Exception("FAIL " + name);
    count++;
}

var calendar = new FriendScheduleCalendar(
    new DateOnly(2026, 8, 31), FriendScheduleFormat.Timezone, 20,
    [
        new(1, 510, 555), new(2, 560, 605), new(3, 625, 670), new(4, 675, 720),
        new(5, 840, 885), new(6, 890, 935), new(7, 955, 1000), new(8, 1005, 1050),
        new(9, 1140, 1185), new(10, 1190, 1235), new(11, 1240, 1285),
    ]);
var courses = new List<FriendScheduleCourse>
{
    new("c1", "合成课程1", 1, 5, 6, [1, 2, 3], [], "合成教师1", "合成教室A001"),
    new("c2", "合成课程2", 5, 3, 4, [], [], "合成教师2", "合成教室A002"),
};
var document = new FriendScheduleDocument(
    "src123", new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.FromHours(8)),
    "262", "2026-2027学年1学期", calendar, FriendScheduleFormat.SortCourses(courses));
var encoded = FriendScheduleFormat.Encode(document);
Check(encoded.Contains("\"format\":\"mychu.schedule\""), "format id");
Check(encoded.Contains("\"firstWeekMonday\":\"2026-08-31\""), "date format");
Check(encoded.Contains("\"exportedAt\":\"2026-12-24T03:00:00+08:00\""), "instant format");
Check(!encoded.Contains("practiceWeeks"), "empty practiceWeeks omitted");
var validation = FriendScheduleValidator.ValidateBytes(Encoding.UTF8.GetBytes(encoded));
Check(validation.IsValid, "roundtrip valid");
Check(validation.Document!.SourceId == "src123" &&
      validation.Document.Calendar.FirstWeekMonday == new DateOnly(2026, 8, 31), "parsed fields");
Check(validation.Document.Courses.Count == 2 && validation.Document.Courses[0].Name == "合成课程1", "sorted courses parsed");
Check(validation.Document.Courses[1].Weekday == 5 && validation.Document.Courses[1].Weeks.Count == 0, "weekday parsed");

var reordered = document with
{
    Courses = FriendScheduleFormat.SortCourses(
    [
        courses[1] with { Id = "x2" },
        courses[0] with { Id = "x1" },
    ]),
};
Check(FriendScheduleFormat.ContentDigest(document) == FriendScheduleFormat.ContentDigest(reordered),
    "digest ignores ids/order");

var badFormat = encoded.Replace("\"mychu.schedule\"", "\"other\"");
Check(FriendScheduleValidator.ValidateBytes(Encoding.UTF8.GetBytes(badFormat)).Rejection ==
      FriendScheduleRejectionKind.UnsupportedFormat, "unsupported format");
Check(FriendScheduleValidator.ValidateBytes([0x7B, 0xFF]).Rejection ==
      FriendScheduleRejectionKind.NotUtf8, "invalid utf8");
Check(FriendScheduleValidator.ValidateBytes(Encoding.UTF8.GetBytes("not json")).Rejection ==
      FriendScheduleRejectionKind.MalformedJson, "malformed json");
Check(FriendScheduleValidator.ValidateBytes(Encoding.UTF8.GetBytes("\uFEFF" + encoded)).Rejection ==
      FriendScheduleRejectionKind.MalformedJson, "bom rejected");
var badWeekday = encoded.Replace("\"weekday\":1", "\"weekday\":8");
Check(FriendScheduleValidator.ValidateBytes(Encoding.UTF8.GetBytes(badWeekday)).Rejection ==
      FriendScheduleRejectionKind.InvalidCourse, "weekday out of range");
var duplicateIds = FriendScheduleFormat.Encode(document with
{
    Courses = [courses[0], courses[1] with { Id = "c1" }],
});
Check(FriendScheduleValidator.ValidateBytes(Encoding.UTF8.GetBytes(duplicateIds)).Rejection ==
      FriendScheduleRejectionKind.DuplicateCourseId, "duplicate course id");
Check(FriendScheduleFormat.SemesterKey(" 2026-2027学年1学期 ") == "2026-2027_1", "semester key sanitize");
Check(FriendScheduleFormat.SemesterKey("___") == "", "semester key empty");
var (shareId, key) = FriendScheduleTransferCipher.Create();
Check(shareId.Length == 64 && key.Length == 43, "cipher token shapes");
var cipher = new FriendScheduleTransferCipher(shareId, key);
var plain = Encoding.UTF8.GetBytes(encoded);
var sealedPayload = cipher.Encrypt(plain);
Check(sealedPayload.Length > 0 && !sealedPayload.Contains("mychu"), "payload encrypted");
Check(cipher.Decrypt(sealedPayload).SequenceEqual(plain), "cipher roundtrip");
try
{
    new FriendScheduleTransferCipher(shareId, "bad-key").Decrypt(sealedPayload);
    Check(false, "wrong key should fail");
}
catch (FormatException)
{
    Check(true, "wrong key rejected");
}
try
{
    cipher.Decrypt(sealedPayload[..^4] + "AAAA");
    Check(false, "tampered payload should fail");
}
catch (FormatException)
{
    Check(true, "tampered payload rejected");
}
Check(FriendScheduleTransferService.IsStudentId("0000000000") && !FriendScheduleTransferService.IsStudentId("12345") &&
      !FriendScheduleTransferService.IsStudentId("abc123456"), "student id rule");
Check(FriendScheduleTransferCipher.RandomToken().Length == 43, "random token length");
var tempRoot = Path.Combine(Path.GetTempPath(), "mychu-friend-store-" + Guid.NewGuid().ToString("N"));
var store = new FriendScheduleStore(tempRoot);
var imported = await store.ImportAsync(document, " 室友小李 ");
Check(imported.Name == "室友小李" && imported.SourceIds.SequenceEqual(["src123"]) &&
      imported.Semesters.Count == 1, "import friend");
var listed = await store.ListFriendsAsync();
Check(listed.Count == 1 && listed[0].FriendId == imported.FriendId, "list friends");
var firstSnapshotId = imported.Semesters[0].SnapshotId;
var snapshotDoc = await store.ReadSnapshotAsync(firstSnapshotId);
Check(snapshotDoc is not null && snapshotDoc.CourseCount == 2, "read snapshot");
var secondSemester = await store.ImportAsync(
    document with { SemesterKey = "262-2", SemesterLabel = "2026-2027学年2学期" }, "室友小李");
Check(secondSemester.Semesters.Count == 2, "second semester appended");
var replaced = await store.ImportAsync(document, "室友小李");
Check(replaced.Semesters.Count == 2 && replaced.Semesters.Count(entry => entry.SemesterKey == "262") == 1,
    "same semester replaced");
Check(await store.ReadSnapshotAsync(firstSnapshotId) is null, "old snapshot removed");
Check(await store.RenameAsync(imported.FriendId, "小李"), "rename friend");
Check((await store.ListFriendsAsync())[0].Name == "小李", "rename persisted");
Check(await store.DeleteAsync(imported.FriendId), "delete friend");
Check((await store.ListFriendsAsync()).Count == 0, "list empty after delete");
var lastSnapshot = replaced.Semesters.First(entry => entry.SemesterKey == "262-2").SnapshotId;
Check(await store.ReadSnapshotAsync(lastSnapshot) is null, "deleted snapshot removed");
if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
Console.WriteLine($"FRIEND SCHEDULE: {count} checks passed");
