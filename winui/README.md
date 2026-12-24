# MyCHU Windows / WinUI 3

Windows 版适配：[mhunice](https://github.com/mhunice)。原版作者：[Rinn](https://github.com/RinnMoe)。

本项目免费，沿用 [MPL-2.0](../LICENSE)；本版源码位于 [mhunice/my_chu_windows](https://github.com/mhunice/my_chu_windows)，上游为 [RinnMoe/my_chu](https://github.com/RinnMoe/my_chu)。

## 功能状态

| 功能 | 当前情况 |
| --- | --- |
| 界面 | WinUI 3 / Fluent，系统主题、浅色与深色，窗口自适应 |
| 登录 | 在学校认证页登录；账号与会话只保存在当前 Windows 用户的数据目录，新用户需自行登录 |
| 首页 | 天气、教学周、今日课程、考试和待办、公共节假日、邮箱未读 |
| 课表 | 教务导入、个人修改、冲突选择、班级课表、学期切换、假期页、`.ics` 导出 |
| 好友课表 | 按学号发送与接收，本地保存、重命名、删除和查看 |
| 课程记录 | 本地笔记、标签、编辑、删除与日期迁移 |
| 教务 | 成绩与绩点、考试、全校排课、空教室与占用详情 |
| 校园服务 | 校历、通知公告、校园地图、宿舍电费、充电桩、体测计算器 |
| 学习服务 | 畅课课件与签到、学习通、智慧树；部分功能使用网页入口 |
| 校园邮箱 | 应用内网页；当前用户的会话使用 Windows DPAPI 加密保存 |
| 设置 | 主题、校区、通知提前时间、开机自启动、更新日志与关于 |
| 尚未适配（清单） | 课程回放、字幕与 AI 摘要；WakeUp 导出；课程空间；Windows 自动更新。手机专属模块不提供。提醒需要应用运行，不是独立后台服务 |

业务功能曾进行实际服务测试，公开文档只记录功能与结果，不保存测试者姓名、学号、邮箱、余额、房间或其他个人数据。学校接口可能变化，不能将历史测试结果视为永久可用承诺。

## 运行与编译

当前提供 Windows x64 构建。需要 WebView2 Runtime；发布包包含 .NET 和 Windows App SDK 运行文件。

编译需要 Windows、.NET 10 SDK 和 Windows SDK。在仓库根目录运行：

```powershell
dotnet build winui/MyChu.WinUI/MyChu.WinUI.csproj -c Debug `
  -p:Platform=x64 -p:WindowsPackageType=None `
  -p:EnableMsixTooling=false -p:WindowsAppSDKSelfContained=true

.\winui\MyChu.WinUI\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\MyChu.WinUI.exe
```

## 发布与隐私

- 程序文件与用户数据分开：程序安装在当前用户的 `Programs\MyCHU`，运行数据保存在 `%LOCALAPPDATA%\MyCHU`。打包只取干净构建输出，不读取用户数据目录。
- 不发布任何人的凭据、Cookie、WebView2 浏览数据、个人课表、成绩、邮箱缓存、截图或测试日志。
- 自动化测试必须使用明显虚构的样例数据，不能复制真实账号或真实服务响应。
- 发布前需对源码、Git 可公开历史、ZIP 和安装器嵌入载荷进行隐私审计。安装器必须嵌入已通过检查的同一个 ZIP。
- 新 Windows 用户第一次使用需自行登录；同一 Windows 用户曾登录过时，会复用该用户自己的本地会话。重装时保留原用户数据不等于把它打进安装包。
- EXE 安装器尚无正式代码签名，Windows 可能提示未知发布者。自签名 MSIX 需要额外配置证书信任，不作为普通用户的首选安装方式。

发布附件以 [Releases](https://github.com/mhunice/my_chu_windows/releases) 的实际内容为准。旧版下载及旧标签已撤回，不应继续分发旧文件。

### 1.0.2 后台、通知与界面修复

- 系统托盘：关闭窗口可选“留在后台”或“直接退出”，可记住选择；“选项 → 通知与提醒”中可改为每次询问或固定行为。托盘左键恢复窗口，右键可退出。
- 开机自启动使用 `--background`（MSIX 使用 StartupTask），启动后不弹主窗口，仅显示托盘图标。
- 单实例：重复启动通过 `Microsoft.Windows.AppLifecycle.AppInstance` 唤回已有实例。
- 通知发送：`AppNotificationManager.IsSupported()` 为 false 的未打包/自包含环境中，自动改用 Windows 经典 `ToastNotificationManager`，通知标题为“课前提醒 / 考试提醒 / 待办截止提醒”。已用独立测试课表验证课前提醒写入 Windows 通知中心（标题、课程名、时间与地点均存在）。
- 考试安排：启动时后台静默刷新，页面先显示 `exam-cache.json` 缓存再刷新；每次读取完整教务学期目录（实测 19 个学期），默认选中当前学年学期；默认筛选“已安排”。修复 `stdExamTable` 只给旧学年选项及导航尚未完成就读取页面的问题。
- 浅色模式修复：设置卡片与次要文字使用 `ThemeResource` 样式；窗口标题栏按钮随浅/深色同步；关于页补充版本号（来自程序集，当前为 Windows v1.0.2）；顶部校园建筑插画改用完整比例图片。
- `ReleaseNotesPage` 默认读取 `Assets/WINDOWS_CHANGELOG.md`，Android 原版日志单独在 `UpstreamReleaseNotesPage` 展示。

### 1.0.1 隐私修订验证

- 文档与测试中的个人信息已移除，测试样例改用虚构数据；输入框不再用真实学号示例。
- `scripts/build_windows_release.ps1` 从新的 staging 目录构建，依次审计程序目录、ZIP 与安装器的完整嵌入载荷；任一步失败即停止。
- `scripts/audit_windows_release.py` 拒绝浏览器数据、用户缓存、凭据、私钥、日志、数据库及调试符号；支持私密标识列表的 UTF-8 / UTF-16 内容检查，不在输出中显示匹配值。
- 发布 ZIP 在独立空数据目录启动，设置页实测“未登录”“尚未保存账号密码”；学校认证页与邮箱输入框均为空，课表未导入。
- 提供 `MYCHU_DATA_DIR` 绝对路径用于隔离测试；隔离运行不写入开机自启动、不修改正式用户数据。正式安装默认目录不变；如隔离配置中放置了提醒数据，通知仍会按该配置正常发送。
- 浅色卡片改为主题资源绑定，内容区分层，标题栏按钮跟随浅/深色；网页初始化前设置主题背景，并在导航时显示加载遮罩，避免露出黑色初始化画面。

构建示例（私密标识列表仅存本机，不提交仓库）：

```powershell
./scripts/build_windows_release.ps1 -Version 1.0.2 -OutputDirectory C:\\BuildOutput\\MyCHU
```

隐私门禁合成测试：13 项；课表规则与存储测试：47 项；好友课表测试：35 项；公共节假日测试：15 项；门户个人数据解析测试：28 项。上述测试不使用真实账号数据。

## 开机自启动与提醒

在“选项 → 通知与提醒”中控制，默认开启。EXE 使用当前用户启动项（带 `--background`），MSIX 使用系统 StartupTask，启动后进入托盘不弹主窗口。

提醒由进程定时调度，窗口关闭到托盘时继续运行，彻底退出后停止。考试、待办等提醒还依赖当前用户成功加载对应服务数据，并受 Windows 通知权限与勿扰模式影响。未打包/自包含环境若系统报告 `AppNotificationManager` 不受支持，会使用系统经典 Toast 通知通道。

## 关于与许可

关于页保留 mhunice（Windows 适配）、Rinn（原版）与原贡献者署名，不展示个人测试身份。许可证全文及第三方声明随程序保留在 `Assets/Licenses` 等目录。

发布修改版时，应向接收者提供本适配对应版本的源码，不能仅给出上游源码链接。MPL-2.0 的义务以 [许可证全文](../LICENSE) 为准。
