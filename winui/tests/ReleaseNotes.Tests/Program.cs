using MyChu_WinUI.Services;

var count = 0;
void Check(bool actual, string name)
{
    if (!actual) throw new Exception("FAIL " + name);
    count++;
}

const string markdown = """
# 更新日志

## [1.5.7] - 2026-12-16

### 新增
- AI助手 问Yui 新增多项能力

### 优化
- 修复桌面小组件加载死循环异常


## [1.5.6] - 2026-12-16

### 新增
- 新增校园邮箱使用指引
- 校园邮箱支持授权码登录
""";
var releases = ReleaseNotesService.Parse(markdown);
Check(releases.Count == 2, "release count");
Check(releases[0].Version == "1.5.7" && releases[0].Date == "2026-12-16", "latest version/date");
Check(releases[0].Sections.Count == 2, "section count");
Check(releases[0].Sections[0].Title == "新增" && releases[0].Sections[0].Entries.SequenceEqual(["AI助手 问Yui 新增多项能力"]), "section entries");
Check(releases[0].Sections[1].Title == "优化", "second section");
Check(releases[1].Version == "1.5.6" && releases[1].Sections[0].Entries.Count == 2, "second release entries");
Check(ReleaseNotesService.Parse("# 更新日志\n").Count == 0, "empty markdown");
var noDate = ReleaseNotesService.Parse("## [1.0.0]\n- 条目\n");
Check(noDate.Count == 1 && noDate[0].Date.Length == 0 && noDate[0].Sections.Count == 1 && noDate[0].Sections[0].Title is null, "no date/section title");
Console.WriteLine($"RELEASE NOTES: {count} checks passed");
