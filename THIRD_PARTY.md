# THIRD_PARTY.md — 第三方组件与许可证

WinIslands 应用本体为 **MIT License**（见 [LICENSE](LICENSE)）。

运行时（发布产物）不依赖任何第三方 NuGet 包，仅使用 .NET 平台自带组件：

| 组件 | 用途 | 许可证 |
| --- | --- | --- |
| .NET 10 Runtime / SDK（Microsoft.NETCore.App, Microsoft.WindowsDesktop.App） | 运行时、WPF、WinForms | MIT |
| Windows SDK 投影 `Microsoft.Windows.SDK.NET.Ref`（CsWinRT） | `Windows.Media.Control`（SMTC）等 WinRT API 互操作 | MIT |
| WPF（WindowsBase, PresentationFramework, PresentationCore） | 界面框架 | MIT |
| Windows Forms（System.Windows.Forms, System.Drawing） | 托盘图标 NotifyIcon、文件夹对话框 | MIT |
| `System.Text.Json`（.NET 内置） | 配置文件序列化 | MIT |
| `System.Net.Http`（.NET 内置） | Cider API / 封面下载 / 在线歌词 | MIT |

> 说明：上述均为 .NET 平台自带组件，随 .NET SDK/Runtime 分发，许可证为 MIT（.NET 使用 MIT，部分组件含 Apache-2.0 头部，详见 .NET 仓库 LICENSE）。

## 开发/测试依赖

| 组件 | 用途 | 许可证 |
| --- | --- | --- |
| xUnit.net v3 (`xunit.v3`) | 单元测试 | Apache-2.0 |
| Microsoft.NET.Test.Sdk | 测试宿主 | MIT |

## 图标与资源
- 应用图标与截图：WinIslands 原创（MIT）。

## 未使用
- 无遥测 / 广告 / 商业组件。

## UI 设计参考 / 移植

| 项目 | 用途 | 许可证 |
| --- | --- | --- |
| 岛仔 Daozai（Renly1994/xiaotang-daozai） | 岛体布局、纯黑配色、字体层级、页标题、圆形徽标、页码豆与组件视觉语言；WPF 端按其设计常量重新设计 | MIT |
| LiquidMusic（JudeKwong） | 歌词滚动 ease-out cubic tween、逐行焦点缩放/透明度、半透明底与柔和投影的视觉语言；WPF 端按相同参数重新设计 | 同作者项目，随本仓库分发 |
| Atrium Desktop（wynter-yaxley/atrium-desktop） | 液态玻璃（Liquid Glass）材质：`glass.hlsl` 的折射/色散/染色/高光数学、`GlassParams` 参数模型、连续圆角（corner profile）、`GlassPreview.cs` 的 CPU 逐像素实现与 Liquid/Frosted 预设数值；WPF 端移植为 `src/WinIslands/Glass/`，逐像素数学保持一致，去掉了 Dock 波峰/尾巴/熔化多形状分支 | MIT |
| Wacisland（GEORGEWWWU/Wacisland） | 灵动岛展开/收起动效：`src/physics.rs` 的解析解弹簧、`k=290 / bounce=0.34` 的宽高圆角同源弹簧、`k×1.05` 临界阻尼 morph 弹簧、收起 `soften_undershoot`、morph 淡入窗口与过渡模糊 σ；WPF 端重写为 `UI/WacislandMotion.cs`（`WacislandSpring` / `WacislandMotion` / `IslandCardMorph`），数学与曲线参数保持一致。许可证副本见 [`licenses/Wacisland-LICENSE.txt`](licenses/Wacisland-LICENSE.txt) | MIT |
| MacDock（Yuniuy/MacDock，上游 GodrezJr2/MacDock） | 底部 Dock 与顶部菜单栏交互：悬停放大的 cos⁴ 波峰（`src/dock.rs` 的 `Magnify` 公式）、固定/运行中应用的排序与提示点、点击启动→激活→再点最小化、启动弹跳、自动隐藏热区、右键固定/移除；菜单栏的 AppBar 预留工作区与全屏隐藏思路（`src/menubar.rs`）。WPF 端重写为 `Services/DockLayoutMath.cs`、`Services/DockApps.cs`、`UI/DockWindow.*`、`UI/MenuBarWindow.*`、`UI/AppBarReservation.cs`，未移植 Genie、雨雪、台前调度、小组件等外围特效。许可证副本见 [`licenses/MacDock-LICENSE.txt`](licenses/MacDock-LICENSE.txt) | MIT |
