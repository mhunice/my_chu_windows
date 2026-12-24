<div align="center">

<img src="logo.png" alt="MyCHU" width="100">

# MyCHU for Windows

长安大学校园助手 [MyCHU](https://github.com/RinnMoe/my_chu) 的 Windows 客户端

**[下载安装版](https://github.com/mhunice/my_chu_windows/releases/download/windows-v1.0.2/MyCHU-Setup-1.0.2-x64.exe)** · [下载免安装版](https://github.com/mhunice/my_chu_windows/releases/download/windows-v1.0.2/MyCHU-portable-1.0.2-x64.zip) · [发布说明](https://github.com/mhunice/my_chu_windows/releases/tag/windows-v1.0.2) · [反馈问题](https://github.com/mhunice/my_chu_windows/issues)

</div>

本项目是 [MyCHU](https://github.com/RinnMoe/my_chu) 的 Windows 适配版本，由 [mhunice](https://github.com/mhunice) 基于 [Rinn](https://github.com/RinnMoe) 的原版项目使用 WinUI 3 重新开发，免费开源。

本软件为学生开发的第三方校园工具，与长安大学官方无关。界面支持浅色、深色及跟随系统主题。

## 主要功能

- **课程表**：支持从教务系统导入课表，切换学期与周次，查看班级课表，手动增改课程及导出 `.ics` 日历文件；支持通过学号与好友互传课表并保存在本地。
- **教务与学习**：支持查询成绩与绩点、考试安排、全校排课及空教室占用情况；接入畅课课件下载、待办与签到，以及学习通、智慧树。
- **校园服务**：提供校园地图（支持地点与教室搜索、部分教学楼室内图，可从课表或考试地点直接跳转定位）、通知公告、校历、宿舍电费、空闲充电桩及体测计算器。
- **邮箱与提醒**：内置校园邮箱入口，登录后可保持会话；首页集中展示当日课程、天气与近期事项，并在课前、考试及待办截止前发送提醒。关闭窗口可选择留在托盘后台运行。

部分服务以内置浏览器方式加载原网页。**安装包不带开发者的账号、密码或登录状态，每个人都需要用自己的账号登录。** 同一台电脑、同一 Windows 用户之前登录过的，会复用本人保存在本机的会话；学校要求重新验证时，仍需再次登录。

## 下载与安装

当前最新版本为 [windows-v1.0.2](https://github.com/mhunice/my_chu_windows/releases/tag/windows-v1.0.2)，仅支持 **Windows x64**：

- **安装版（约 180 MB）**：下载 [MyCHU-Setup-1.0.2-x64.exe](https://github.com/mhunice/my_chu_windows/releases/download/windows-v1.0.2/MyCHU-Setup-1.0.2-x64.exe)，运行安装程序即可，安装完成后会自动创建桌面与开始菜单快捷方式。
- **免安装版（约 110 MB）**：下载 [MyCHU-portable-1.0.2-x64.zip](https://github.com/mhunice/my_chu_windows/releases/download/windows-v1.0.2/MyCHU-portable-1.0.2-x64.zip)，完整解压后运行目录内的 `MyChu.WinUI.exe`（请保留整个文件夹，不要单独将 exe 移出）。

如需核对安装包完整性，可查看 [SHA256SUMS.txt](https://github.com/mhunice/my_chu_windows/releases/download/windows-v1.0.2/SHA256SUMS.txt)。

安装与运行说明：

- 安装包已包含所需的 .NET 运行时，无需额外安装运行环境。若软件内嵌网页无法打开，请检查并安装 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)（Windows 11 通常已预装）。
- 由于项目暂未配置正式代码签名证书，运行安装程序时 Windows 可能提示“未知发布者”，选择继续运行即可。

## 通知与自启动

软件默认开启开机自启动，可在「**选项 → 通知与提醒**」中关闭，并自定义各类提醒的提前时间。开机启动时默认留在右下角系统托盘，不弹出主窗口。

点击窗口右上角 × 时可选择「留在后台（缩小到托盘）」或「直接退出」，也可以记住选择并在通知设置中修改；托盘图标右键可重新打开或彻底退出。应用留在托盘时，课前、考试和待办提醒会继续运行；**直接退出后不会继续推送通知**。如开启后仍未收到提醒，请检查 Windows 通知权限及勿扰模式设置。

## 当前限制

与移动端原版相比，Windows 版仍有部分功能未完整迁移：

- 课程记录目前仅支持本地文本笔记，暂不支持课堂回放、字幕及 AI 摘要。
- 课表目前支持导出 `.ics` 日历文件，暂不支持 WakeUp 导出。
- 未包含云达人插座、淘宝取件码等移动端专属功能，课程空间暂未接入。
- 暂不支持自动更新，发布新版本后需前往 Releases 页面手动下载。

详细的适配进度与源码编译方式请参阅 [开发文档](winui/README.md)。Windows 原生客户端源码位于 [winui](winui) 目录，仓库根目录同时保留了原版 Flutter 代码。

## 问题反馈

使用中遇到问题或有改进建议，欢迎前往 [Issues](https://github.com/mhunice/my_chu_windows/issues) 提交反馈。描述问题时请尽量说明复现步骤，并附上报错信息或截图；提交前请注意隐去学号、密码等个人敏感信息。

## 作者与致谢

- **Windows 版适配**：[mhunice](https://github.com/mhunice)
- **原版作者**：[Rinn](https://github.com/RinnMoe)
- **原项目贡献者**：znm2500、Qishihe、lzy718cr-code

感谢原项目，以及 [HFUT-Schedule](https://github.com/Chiu-xaH/HFUT-Schedule)、[DanXi](https://github.com/DanXi-Dev/DanXi) 等开源项目带来的帮助与启发。

## 开源协议

本项目基于 [MPL-2.0](LICENSE) 协议开源。如对代码进行修改并重新分发，请保留原有许可声明并公开对应版本的源码。本 Windows 版的完整源码托管于 [mhunice/my_chu_windows](https://github.com/mhunice/my_chu_windows)。
