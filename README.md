<div align="center">

<img src="logo.png" alt="MyCHU Logo" width="100">

# MyCHU · Windows / WinUI 3

**长安大学第三方校园助手 · Windows 原生适配版**

由 [mhunice](https://github.com/mhunice) 适配 Windows，基于 [RinnMoe/my_chu](https://github.com/RinnMoe/my_chu)。

[![Windows](https://img.shields.io/badge/Windows-x64-0078D4?logo=windows)](https://github.com/mhunice/my_chu)
[![WinUI 3](https://img.shields.io/badge/UI-WinUI%203-512BD4)](https://learn.microsoft.com/windows/apps/winui/winui3/)
[![License: MPL 2.0](https://img.shields.io/badge/License-MPL%202.0-blue)](LICENSE)

[功能介绍](#主要功能) · [安装说明](#安装与运行) · [开发构建](#开发与构建) · [详细适配状态](winui/README.md) · [问题反馈](https://github.com/mhunice/my_chu/issues)

</div>

## 这是什么？

这是 MyCHU 的 **Windows 桌面适配仓库**，当前开发重点是使用 **C# / .NET 10 + WinUI 3** 实现的原生客户端，而不是把 Flutter 手机界面直接搬到电脑上。

Windows 版采用 Fluent 风格、系统主题与自适应布局，提供课表、成绩、考试安排、校园服务等功能。需要网页承载的业务使用应用内 WebView2 打开。

- **WinUI 版作者：** [mhunice](https://github.com/mhunice)。
- **原项目作者：** [Rinn / RinnMoe](https://github.com/RinnMoe)。
- **上游项目：** [RinnMoe/my_chu](https://github.com/RinnMoe/my_chu)。
- **本适配版源码：** [mhunice/my_chu](https://github.com/mhunice/my_chu)。
- **免费提供，沿用 MPL-2.0 许可。**

> 本项目是第三方校园助手，不是学校官方客户端。Windows 版尚未与原版全部功能等价；请以本页及 [WinUI 详细状态表](winui/README.md) 为准，不要把上游手机端的功能列表理解为 Windows 版均已支持。

## 主要功能

| 模块 | Windows 版功能 |
| --- | --- |
| 首页焦点 | 天气、教学周、今日课程、考试与课程待办、节假日与邮箱未读提示、快捷入口 |
| 课表 | 教务导入、按周查看、个人课程添加与编辑、多课程冲突选择、班级课表、切换学期、假期页、导出 `.ics` |
| 好友课表 | 按学号发送与接收、好友备注管理、保存多个学期、只读课表查看 |
| 课程记录 | 课程本地笔记、标签、编辑与日期迁移 |
| 教务查询 | 成绩与绩点、考试安排、全校排课查询、空教室与占用时段 |
| 校园地图 | 校区切换、楼宇与教室搜索、部分楼宇室内楼层地图、从课程和考试地点跳转定位 |
| 校园信息 | 校历、通知公告、门户个人数据、我在长大服务目录 |
| 学习服务 | 畅课课件、畅课签到、学习通、智慧树；部分服务保留网页入口 |
| 校园生活 | 宿舍电费、空闲充电桩、体测计算器等 |
| 校园邮箱 | 应用内网页收发邮件；本机加密保存会话，重新打开时恢复登录态 |
| 提醒与设置 | 课前、考试、待办截止提醒；开机自启动开关；浅色 / 深色 / 跟随系统、校区设置 |

部分查询需要统一身份认证、独立服务账号或相应网络访问条件。服务端接口、验证码和会话有效期以实际服务为准。

### 与手机端的主要差异

- Windows 课表导出提供 `.ics`，不提供 Android 专属的 WakeUp 导出。
- 课程记录目前是本地笔记，不包含回放、字幕和 AI 摘要。
- 好友课表通过独立管理 / 查看页面进入。
- 云达人插座、淘宝取件码等手机专属模块不在 Windows 版目录中。
- 部分功能使用网页入口；课程空间等尚未接入的项目会给出提示。
- Windows 版目前没有内置自动更新，更新日志不等于 Windows 安装包的自动升级服务。

## 安装与运行

目前准备了 **x64 EXE 安装版、免安装 ZIP 和 MSIX 包**。当前仓库已公开源码，**安装包尚未上传到 GitHub Releases**；在发布附件前，源码仓库页面不能直接下载安装程序。后续请以 [本仓库 Releases](https://github.com/mhunice/my_chu/releases) 的实际附件为准，不要下载上游 Android 安装包来安装 Windows 版。

### 推荐：EXE 安装版

文件名：`MyCHU-Setup.exe`。

1. 运行安装程序，安装到当前用户的 `%LOCALAPPDATA%\Programs\MyCHU`。
2. 安装程序创建开始菜单和桌面快捷方式，无需管理员权限。
3. 安装完成后启动应用，在需要时完成校园账号登录。
4. 可在 Windows「设置 → 应用 → 已安装的应用」中卸载，卸载时保留用户数据。

**EXE 安装版不要求安装 MSIX 自签名证书。** 目前安装器未使用受信任的生产代码签名证书，Windows 仍可能显示未知发布者或 SmartScreen 提示；这与 MSIX 的证书信任错误是两回事，也不代表已通过 Microsoft Store 审核。

### 免安装版

文件名：`MyCHU-portable-1.0.0-x64.zip`。

解压整个压缩包后运行其中的 `MyChu.WinUI.exe`。不要单独拷贝 EXE：程序还需要同目录的 DLL、PRI 和资源文件。

### MSIX 安装版

文件名：`MyCHU_1.0.0.0_x64.msix`。

当前使用自签名开发证书，目标电脑必须先信任对应的发布证书，否则会出现 `0x800B0109` 等签名信任错误。**如果希望普通用户直接安装，请优先选择 EXE 安装版。** 后续可使用受信任的生产签名或 Microsoft Store 分发来改善安装体验。

### 运行环境

- 当前发布构建为 **Windows x64**；尚未交付 ARM64 / x86 安装包。
- 已在当前 Windows 开发机上验证安装、启动与卸载；没有完成所有 Windows 版本、全新系统环境的兼容性测试。
- 发布包包含 .NET 与 Windows App SDK 运行文件，不要求先安装开发用 SDK。
- 网页与认证功能需要 **Microsoft Edge WebView2 Runtime**；如果系统未安装，需要补装。

## 开机自启动与通知

在「**选项 → 通知与提醒 → 开机自启动**」中控制，默认开启。

- EXE 安装版 / 免安装版：使用当前用户的 Windows 启动项。
- MSIX 版：使用系统 `StartupTask`；系统设置中被用户禁用后，需要按系统提示重新开启。
- 课前、考试、待办提醒由应用进程调度。**开机自启动不是独立后台服务：手动关闭应用后不会继续调度新提醒。**
- 还需要在 Windows「设置 → 系统 → 通知」中允许应用通知；勿扰模式等系统设置可能影响显示。

## 开发与构建

WinUI 工程位于 [winui/MyChu.WinUI](winui/MyChu.WinUI)，详细适配记录、测试说明和打包命令见 [WinUI 开发文档](winui/README.md)。

需要 Windows 开发环境、**.NET 10 SDK**、Windows SDK，以及能正常还原 NuGet 依赖的网络。只开发 WinUI 客户端不需要先构建 Flutter 工程。

在仓库根目录执行：

```powershell
git clone https://github.com/mhunice/my_chu.git
cd my_chu

dotnet build winui/MyChu.WinUI/MyChu.WinUI.csproj -c Debug `
  -p:Platform=x64 `
  -p:WindowsPackageType=None `
  -p:EnableMsixTooling=false `
  -p:WindowsAppSDKSelfContained=true

.\winui\MyChu.WinUI\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\MyChu.WinUI.exe
```

目录说明：

| 目录 | 用途 |
| --- | --- |
| [winui/MyChu.WinUI](winui/MyChu.WinUI) | C# / WinUI 3 客户端 |
| [winui/tests](winui/tests) | 解析、规则和存储等独立测试项目 |
| [winui/installer/MyCHU.Setup](winui/installer/MyCHU.Setup) | 当前用户 EXE 安装器源码 |
| [lib](lib) | 保留的上游 Flutter 代码与业务规则参考 |
| [windows](windows) | Flutter Windows 宿主，不是 WinUI 工程 |

构建输出、安装包和签名私钥不提交到源码仓库。原版 [CHANGELOG](CHANGELOG.md) 主要记录上游版本；本适配的进展以 [WinUI 文档](winui/README.md) 和本仓库提交记录为准。

## 反馈与贡献

Windows 适配问题请提交到 **[mhunice/my_chu Issues](https://github.com/mhunice/my_chu/issues)**，尽量提供 Windows 版本、安装方式、复现步骤及已脱敏的截图 / 错误信息。请勿提交密码、Cookie、登录令牌或其他账号隐私。

欢迎通过 Pull Request 改进 Windows 适配。提交代码时请保留原作者及第三方许可证声明。

## 致谢与开源协议

感谢原项目作者 **Rinn**，以及原项目贡献者 **znm2500、Qishihe、lzy718cr-code**。本 Windows 版基于上游源码与业务规则适配，不将原项目开发成果归为 Windows 适配作者独立原创。

沿用原项目鸣谢：[HFUT-Schedule](https://github.com/Chiu-xaH/HFUT-Schedule)、[DanXi](https://github.com/DanXi-Dev/DanXi) 等项目带来的启发，以及同学们的反馈。随包第三方代码和资源按各自许可证提供，相关声明见 [许可证资源目录](winui/MyChu.WinUI/Assets/Licenses)。

本适配版免费提供，使用 **[Mozilla Public License 2.0（MPL-2.0）](LICENSE)**。分发安装包时，应保留必要的许可声明，并向接收者提供对应版本、受 MPL 覆盖部分的源码获取方式；仅给上游仓库链接不能替代本适配修改的源码。本适配版源码地址为：

**https://github.com/mhunice/my_chu**
