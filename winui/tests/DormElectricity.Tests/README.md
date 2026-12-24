# DormElectricity 离线回归

独立 .NET 10 console 工程，无 PackageReference，无第三方 NuGet 包。`NuGet.Config` 清空包源，restore 只使用已安装 SDK 的框架引用。

在仓库根目录运行：

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' run --project winui/tests/DormElectricity.Tests/DormElectricity.Tests.csproj -c Release
```

若 dotnet 已在 PATH，可直接使用 `dotnet run --project winui/tests/DormElectricity.Tests/DormElectricity.Tests.csproj -c Release`。

任一断言失败时进程退出码为 1；成功为 0，末行输出通过/失败数。

## 真实源码与离线边界

- 直接 link 产品的 `ElectricityParser.cs`，不维护解析器副本。
- 模型/异常与 transport 耦合在 `DormElectricitySessionService.cs`，故 link 该文件全部真实源码，不截取、不伪造类型。
- 默认执行 116 组 parser、9 组 mock transport 和 13 组 period 测试，共 138 组。transport 用注入 handler 核验请求，不访问业务网络。
- link 真实 `ElectricityPeriod.cs`，覆盖周一开周、闰年、跨月跨年、全年月首日、未来月份裁剪和周期移动。
- `LiveProbe.cs` 仅显式传入 `--live ROOM_ID BUILDING_INFO METER YYYY-MM` 时执行指定房间/表号的只读集成验证；不枚举房间、不输出 Cookie，默认测试不会调用此入口。
- parser 测试仅使用本地字符串 fixture；不实例化或调用服务，无 HTTP、房间枚举、真实业务 API 请求。
- 不依赖 WinUI、Windows App SDK、应用启动或 UI 状态；不负责验证上游可用性或 UI 绑定。

## 覆盖范围

- meters：字符串/整数表号、去重、用途括号提取/名称回退、单/双引号 JSON 字面量、上游错误提示、非法形状和表号。
- balance：所有字段、空值占位符、空白裁剪、负数/零、固定时间、Unicode/转义、重复 ref、超长文本、非有限值、地区设置无关。
- bill：非空数值回归、四种 JSON 包装与字符串化包装、嵌套、null fallback、重复键、HTML 单/双引号/裸键；返回元数据与内层月份隔离；错误类型/坏 JSON/深度限制。
- daily：`sj` + `ydl`/`ydje` 原版字段、非空图表数值与求和、降序、闰日、缺省值、非法日期、跨月、重复日期、response/HTML 月份隔离。
- literal：转义引号、反斜线、Unicode、坏转义、截断、拒绝表达式、超长未闭合输入；非回溯正则加顺序字面量读取，不求值页面 JavaScript。

## 解析边界

对齐 Dart 的 JSON 包装遍历上限 5 次。HTML 账单必须显式提供匹配月份；daily 可无 HTML month，但 response 月份及每行实际日期必须匹配。daily 重复日期直接拒绝，而非静默去重。缺失的单项数值保留 null，不伪造为零。

保留 WinUI 原有 `upstream:` 详细错误消息扩展。HTML 对象采用严格的字面量读取器，额外避免原版正则的局部匹配：拒绝表达式或半截数字，允许字符串中的花括号。测试长坏输入有 10 秒宽松回归门槛（非性能基准）。
