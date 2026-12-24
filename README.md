<div align="center">

<img src="logo.png" alt="MyCHU" width="100">

# MyCHU for Windows

长安大学校园助手，现在电脑上也能用了。

**[下载安装版](https://github.com/mhunice/my_chu/releases/download/windows-v1.0.0/MyCHU-Setup.exe)** · [下载免安装版](https://github.com/mhunice/my_chu/releases/download/windows-v1.0.0/MyCHU-portable-1.0.0-x64.zip) · [发布说明](https://github.com/mhunice/my_chu/releases/tag/windows-v1.0.0) · [反馈问题](https://github.com/mhunice/my_chu/issues)

</div>

这是 MyCHU 的 Windows 版，由 [mhunice](https://github.com/mhunice) 基于 [Rinn 的原项目](https://github.com/RinnMoe/my_chu) 适配，**免费、开源**。

界面用 WinUI 3 重新做了，支持浅色、深色和跟随系统主题，也能随窗口大小调整布局。这是同学开发的第三方工具，不是学校官方软件。

## 能做什么

- **看课表**：从教务系统导入，切换周次和学期，也能自己加课、改课，查看班级课表，导出到日历。
- **和好友分享课表**：输入学号发送，接收后可以保存在电脑上，随时查看。
- **查成绩、考试和空教室**：查看绩点、考试时间地点、全校排课和教室占用情况。
- **找教学楼和教室**：校园地图支持地点搜索，部分楼栋能看室内地图，课表里的教室也可以直接点过去。
- **处理学习上的事**：查看畅课课件和待办，使用畅课签到、学习通、智慧树等服务。
- **查校园信息**：通知公告、校历、宿舍电费、空闲充电桩，还有体测计算器。
- **收校园邮件**：在软件里打开邮箱，登录后可以记住登录状态。
- **接收提醒**：课前、考试和待办截止前提醒，首页也会显示当天课程、天气和近期事项。

有些功能会在软件里打开对应网页。需要账号的服务，第一次使用时按提示登录即可；学校要求重新登录时仍需重新验证。

## 下载安装

**[Windows v1.0.0 已发布](https://github.com/mhunice/my_chu/releases/tag/windows-v1.0.0)**，选一个下载就行：

- **[安装版（约 180 MB）](https://github.com/mhunice/my_chu/releases/download/windows-v1.0.0/MyCHU-Setup.exe)**：双击安装，装好后从桌面或开始菜单打开。不需要另装证书。
- **[免安装版（约 110 MB）](https://github.com/mhunice/my_chu/releases/download/windows-v1.0.0/MyCHU-portable-1.0.0-x64.zip)**：完整解压后运行里面的 `MyChu.WinUI.exe`。别只拿走那个 EXE，同文件夹里的其他文件也要保留。

想核对下载的文件，可以查看 [SHA-256 校验值](https://github.com/mhunice/my_chu/releases/download/windows-v1.0.0/SHA256SUMS.txt)。

目前只有 **Windows x64** 版本。安装包带有所需的 .NET 运行文件，不用自己装开发工具。网页打不开时，可以检查电脑是否安装了 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。

安装程序目前没有正式代码签名，Windows 可能提示“未知发布者”。MSIX 包还需要额外信任证书，普通使用建议选 EXE 安装版。

## 关于通知

默认开启开机自启动，可以在「**选项 → 通知与提醒**」里关闭，也能调整各类提醒的提前时间。

**想收到提醒，就要让软件保持运行。关掉软件后不会继续提醒。** 同时记得允许 Windows 通知，勿扰模式也可能让通知不弹出来。

## 还有哪些没做

Windows 版还没把手机版的功能全搬过来：

- 课程记录目前只能记笔记，没有回放、字幕和 AI 摘要。
- 课表可以导出日历文件（`.ics`），暂不提供 WakeUp 导出。
- 云达人插座、淘宝取件码没有做；课程空间也还没接入。
- 目前没有自动更新，需要手动下载新版本。

更详细的进度和编译方法在 [开发文档](winui/README.md)。Windows 原生客户端的代码在 [winui](winui) 目录，仓库里也保留了原版 Flutter 代码。

## 遇到问题

到 [Issues](https://github.com/mhunice/my_chu/issues) 留言，写一下怎么操作会出问题，最好附上报错或截图。发之前记得遮住学号、密码等个人信息。

## 作者与致谢

- **Windows 版适配**：[mhunice](https://github.com/mhunice)
- **原版作者**：[Rinn](https://github.com/RinnMoe)
- **原项目贡献者**：znm2500、Qishihe、lzy718cr-code

感谢原项目，以及 [HFUT-Schedule](https://github.com/Chiu-xaH/HFUT-Schedule)、[DanXi](https://github.com/DanXi-Dev/DanXi) 等项目带来的帮助和启发。

本项目使用 [MPL-2.0 协议](LICENSE)。如果你修改后再发给别人，请保留许可声明，并提供对应版本的源码。本 Windows 版的源码就在[这个仓库](https://github.com/mhunice/my_chu)。
