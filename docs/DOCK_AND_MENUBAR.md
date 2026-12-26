# Dock 与顶部菜单栏

WinIslands 在灵动岛之外新增两件 macOS 风格的桌面部件：底部 **Dock** 与顶部 **菜单栏**。
交互参考 [Yuniuy/MacDock](https://github.com/Yuniuy/MacDock)（MIT，上游 GodrezJr2/MacDock），
WPF 端重新实现；许可证副本见 [`licenses/MacDock-LICENSE.txt`](../licenses/MacDock-LICENSE.txt)。

## Dock

位置：主屏底部居中，横跨主屏宽度；窗口不抢焦点（`WS_EX_NOACTIVATE` + `WM_MOUSEACTIVATE = MA_NOACTIVATE`），
空白区域通过 `WM_NCHITTEST` 返回 `HTTRANSPARENT` 点击穿透。

默认尺寸（与 MacDock 对齐）：图标 38 DIP、放大 1.55×、影响范围 141 DIP（`3 × (38 + 9)`）、间距 9 DIP、
底板内边距 12 / 11.5 DIP → 底板高 61 DIP。

| 功能 | 行为 |
| --- | --- |
| 图标组成 | 固定应用（用户顺序）→ 最近使用（未固定、最多 3 个，去重）→ 其余运行中应用（按名称排序）→ 内置入口：应用 / 下载 / 回收站；同一 exe 只出现一次 |
| 默认固定项 | Explorer、记事本、画图、计算器、cmd、Windows Terminal、Edge、Chrome 中本机存在的项（`DockAppInfo.CreateDefaultPinnedApps`） |
| 悬停放大 | 指针下的图标放大到 `DockMagnification` 倍，向两侧按 `cos⁴(π·d / (2R))` 衰减（`R = DockMagnificationRange`）；图标底边锚定向上长，背景胶囊随放大后的宽度展开 |
| 悬停名称 | 指针落在图标上时，在图标上方显示应用名称气泡（`DockLabel` / `DockLabelText`，圆角、随主题配色、水平居中并夹在窗口内）；移开 / 拖拽 / 右键菜单打开时立即隐藏；不再使用系统 `ToolTip` |
| 点击 | 未运行 → `Process.Start`（Shell 启动）；运行中 → `ShowWindow` 恢复 + `SetForegroundWindow`（失败回退 `SwitchToThisWindow`）；已是前台 → 最小化 |
| 启动变体 | **Shift+Click / 中键** → 再启动一次打开新窗口；**Alt+Click**（运行中）→ 最小化该应用全部窗口 |
| 运行提示 | 运行中应用图标下方显示主题强调色小圆点；图标右上角可从窗口标题 `(N)` / `（N）` 解析未读徽标（1–999） |
| 启动反馈 | 新启动时图标上下弹跳（0.62 秒、两次衰减弧） |
| 最近使用 | 点击未固定应用后写入 `DockRecentApps`（最新在前、最多 3 个）；右键可「从最近使用中移除」 |
| 右键菜单 | 前 12 个窗口标题（点击恢复该窗口）、新建窗口（Shift+Click）、关闭当前窗口…（确认后 `SC_CLOSE`，不强杀）、显示所有窗口、最小化全部、最近使用移除、固定 / 从 Dock 移除、在资源管理器中显示、Dock 设置…、退出应用…（确认后向全部窗口发 `SC_CLOSE`） |
| 板面右键菜单 | 开启 / 关闭自动隐藏；显示最近应用、应用入口、下载文件夹、回收站、未读徽标、隐藏任务栏的勾选项；应用库…；Dock 设置… |
| 拖拽 | 固定应用可左右拖动重排（落点按图标中心计算，拖动中图标跟随并放大）；拖出底板 60 DIP 以上松手取消固定 |
| 应用库 | 内置「应用」入口打开 `DockAppsWindow`：枚举开始菜单快捷方式，支持搜索、双击 / 启动、固定 / 取消固定到 Dock |
| 下载 / 回收站 | 「下载」打开用户 Downloads 文件夹；「回收站」打开回收站，右键「清空回收站…」确认后调用 `SHEmptyRecycleBin` |
| 自动隐藏 | 默认关闭（Dock 启用后默认常驻显示）；开启后指针到主屏底边 2px 热区滑出；离开 Dock 与热区 420ms 后收回。设置版本 11 起旧配置一次性迁移为显示，之后可手动重新开启 |
| 工作区 | Dock 启用、未自动隐藏且「保证应用窗口不被 Dock 覆盖」开启（默认 true）时注册底部 AppBar（ABE_BOTTOM）：**只预留胶囊条本身的高度**（`_barHeight`），胶囊底边贴齐原工作区底部、上沿正好是新的工作区下沿，不再把底边距和放大空间算进去；取消该选项或自动隐藏时不占工作区、释放全部底部空间（窗口可延伸到 Dock 后面） |
| 全屏隐藏 | 每 0.9 秒检查 `SHQueryUserNotificationState`，全屏 / 独占全屏 / 演示模式（2/3/4）时收起，退出后恢复 |
| 隐藏任务栏（可选，默认关） | 设置 / 板面菜单打开后隐藏 `Shell_TrayWnd` 与 `Shell_SecondaryTrayWnd`；关闭选项、关闭 Dock、退出应用时恢复（不结束 Explorer） |
| 背景 | 与灵动岛相同的液态玻璃图层（`WinIslands.Glass.LiquidGlassLayer`）；玻璃关闭、性能画像降级或截图排除失败时回退半透明底色 |
| 设置 | 「设置 → Dock 设置 → Dock」：总开关（默认关）、自动隐藏、保证应用窗口不被 Dock 覆盖（默认开）、显示运行中程序、最近使用、应用入口、下载、回收站、未读徽标、隐藏 Windows 任务栏、图标大小、放大倍率、影响范围、图标间距、底边距、固定应用列表（添加 / 移除 / 恢复默认 / 同步 Windows 任务栏固定顺序） |
| 减少动态效果 | `ReduceMotion` 时关闭放大，图标保持 1× |

窗口层级：Dock 每 2 秒（显示时）重新 `SetWindowPos(HWND_TOPMOST)`，确保压在同样位于 topmost 层的 Windows 任务栏之上；
任务栏仅在用户显式打开「隐藏 Windows 任务栏」时被隐藏。

## 顶部菜单栏

位置：主屏顶部横跨全宽，高 `MenuBarHeight`（默认 28 DIP），`Topmost` + `NoActivate` + `ToolWindow`。

- 左侧：WinIslands 徽标菜单 → 当前前台应用名称（Explorer 显示为「访达」/ Finder）→ **当前应用的原生菜单镜像**。
  - 徽标菜单：关于 WinIslands、设置…、Dock 设置…、菜单栏设置…、插件…、GitHub 仓库、使用文档、
    显示或隐藏灵动岛、启用 Dock、启用菜单栏、**系统**（锁定屏幕 / 睡眠 / 重新启动… / 关机… / Windows 设置 / 任务管理器 / Microsoft Store）、检查更新…、退出 WinIslands。
  - 原生菜单：每 0.35 秒读取 `GetForegroundWindow`；用 `GetMenu` / `GetSubMenu` / `GetMenuItemInfo` 等枚举顶层与子菜单
    （文字去掉 `&`、`\t` 后拆出快捷键；禁用 / 勾选状态保留，最多 4 层、220 项），点击后向目标窗口 `PostMessage(WM_COMMAND, id)`。
  - 通用回退菜单：窗口没有原生 `HMENU`（Chromium / Electron / UWP 等）时显示 文件 / 编辑 / 查看 / 窗口 / 帮助：
    关闭窗口、撤销 / 剪切 / 复制 / 粘贴 / 全选（激活目标后 `keybd_event` 发送 Ctrl+…）、重新加载 F5、全屏 F11、
    最小化、最大化 / 还原、关闭；帮助含关于 WinIslands / GitHub / 使用文档。
- 中央：**实时灵动岛缺口**。`CompositionTarget.Rendering` 每帧经 `MenuBarActions.GetIslandCard` 取主屏卡片的
  `IslandCardShape`（`IslandWindow.CurrentCardScreenRect` + `CurrentCardCornerRadius`，随展开 / 收起形变），由纯函数
  `Services/MenuBarGapMath.Compute` 换算成窗口内缺口（外扩 4 DIP，边界夹取）。
  `BarRoot.Clip` 用 `CombinedGeometry(Exclude)` 排除一个**紧贴岛体圆角的缺口**：用当前卡片圆角半径 + 4 DIP 画圆角矩形，
  并把顶部平直段 (宽 = 缺口宽 − 2 × 半径) 向上延伸到菜单栏顶边 —— 菜单栏从顶边完全断开，两侧顺着岛体圆肩收窄，而不是一个比岛大的方框。
  `LeftMenusClip` / `RightStatusClip` 的 `MaxWidth` 按缺口外接宽度限制在两侧；缺口区域在 `WM_NCHITTEST` 用同一几何的
  `FillContains` 判定并返回 `HTTRANSPARENT`。收起变窄、展开变宽（旧方框约 322 DIP 恒定；新轮廓紧凑时顶部约 246 DIP、到菜单栏下沿约 310 DIP），隐藏时自动合拢。
- **为灵动岛预留**：菜单栏的 AppBar 会把顶部工作区缩小 `MenuBarHeight`，但 `IslandWindow.TopAppBarOverlap` 会抵消这段收缩，
  `Reposition()` 用 `OffsetY - TopAppBarOverlap` 计算，让灵动岛继续贴在屏幕顶端（`y = OffsetY`，默认 6 DIP），
  不会被菜单栏挤到下面。
- 右侧（全部是按钮，点击打开圆角 + 玻璃面板）：后台应用（`BtnBackgroundApps`，列出当前窗口点击激活）、电量（无电池时隐藏，面板含百分比 / 充电状态 / 电池设置入口）、
  网络（活动网卡、当前 SSID、`netsh wlan show networks` 可用网络一键连接、网络设置；`netsh` 查询放在后台线程，先显示「正在读取 Wi‑Fi 信息…」）、搜索（应用库搜索窗口）、
  控制中心（Wi‑Fi / 蓝牙 Radio 开关、夜间模式、静音、主音量滑块、设置 / 任务管理器）、日期与时钟（月历面板，今天高亮）。
- **悬停切换**：`_activeMenu` / `_activeMenuAnchor` 记录当前打开的菜单；`TrackOpenMenuHover()` 由 20ms 的 `DispatcherTimer`（Input 优先级）驱动，
  用 `PointToScreen` 缓存的按钮屏幕像素矩形与 `GetCursorPos` 的光标坐标直接比较——鼠标移到另一个菜单 / 状态按钮时关闭当前菜单并触发按钮的 Click
  打开新面板（搜索按钮除外）。不再挂 `CompositionTarget.Rendering`，也去掉了每帧 `InputHitTest`；缺口更新改由 33ms 的后台优先级计时器驱动。
- **全透明（默认）**：`AppSettings.MenuBarTransparent` 默认 `true`。`ApplyTheme` 把 `BarRoot` 的 `Background` / `BorderBrush` 设为透明并禁用 `BarGlass`，只留下菜单文字与状态按钮；
  `WM_NCHITTEST` 对非按钮区域（先 `InputHitTest`，再沿可视树找 `Button`）返回 `HTTRANSPARENT`，空白处点击穿透。设置卡片新增「全透明（不显示底板与玻璃）」勾选框；
  取消勾选后恢复下面的半透明 / 纯色底板与玻璃。缺口区域始终用 `_notchHole.FillContains` 返回 `HTTRANSPARENT`。
- **菜单栏液态玻璃（关闭全透明时）**：`BarGlass` 为 `WinIslands.Glass.LiquidGlassLayer`（Menu 级材质，主题染色）；`ApplyTheme` 先 `DesktopBackdropCapture.ExcludeFromCapture(hwnd,true)`，
  成功且 `GlassMode.IsEnabled` 且非 `PerformanceProfile.PreferReducedEffects` 且 `!MenuBarTransparent` 才 `IsActive`；关闭 / 降级 / 抓屏失败时保留 `BarRoot` 的半透明 / 纯色底板。全屏隐藏时关闭图层，退出时 `Dispose`。
- **AppBar**：通过 `SHAppBarMessage`（`ABM_NEW / ABM_QUERYPOS / ABM_SETPOS`）向 Windows 预留顶部工作区，最大化窗口会停在菜单栏下方。关闭菜单栏（或退出应用）时 `ABM_REMOVE` 释放工作区。
- **全屏隐藏**：每 1.5 秒查询 `SHQueryUserNotificationState`，进入全屏应用（`QUNS_BUSY`）、独占全屏（`QUNS_RUNNING_D3D_FULL_SCREEN`）或演示模式（`QUNS_PRESENTATION_MODE`）时收起，退出后恢复。
- 设置：「设置 → 菜单栏设置 → 菜单栏」：总开关、全透明（默认勾选）、时间 / 日期 / 电量 / 网络四个状态项、菜单栏高度、背景不透明度、纯色背景（后三项仅在取消全透明后生效）。
- **弹出菜单**：菜单栏与 Dock 的右键 / 下拉菜单复用 `UI/MenuStyle.xaml` 与 `MenuGlass`，
  圆角 13、菜单项圆角 8，打开时启用 Menu 级液态玻璃（透明度 ≤ 0.62、模糊 ≥ 0.70）；
  玻璃关闭 / 性能画像降级 / 无法排除抓屏时回退为当前主题的圆角实色菜单（`UI/GlassMenuStyler.cs`）。

## 设置左侧导航：四组

`SettingsWindow` 的左侧 `NavList` 改为带分组标题的单一列表：

| 组 | 页面（Tab 索引） |
| --- | --- |
| 灵动岛设置 | 通用(0)、快捷操作(1)、外观(2)、组件(3)、页面管理(5)、媒体(6)、上岛 API(7)、更新(8)、勿扰(9)、通知(10)、关于(11) |
| Dock 设置 | Dock(12) |
| 菜单栏设置 | 菜单栏(13) |
| 插件 | 插件管理(4) |

实现要点：

- 导航项用 `Tag` 存 Tab 索引；分组标题是 `IsEnabled=False` 的不可选 `ListBoxItem`，因此 `NavList.SelectedIndex` 不再等于 `MainTabs.SelectedIndex`，相关代码统一用 `SelectNavForTab` / `NavTabIndexOf`。
- 搜索别名数组删除了历史遗留的「歌词」空组，补齐 Dock 与菜单栏别名；搜索可找到新页面的 `Lbl*` / CheckBox 标签。
- `SettingsWindow.ShowTab(key)` 支持 `dock` / `menubar` / `plugins` / `about` 等稳定键；`App.OpenSettings(tabKey)` 会把目标页带给新窗口或已打开的设置窗口。
- 设置仍然是 Working 副本 + 300ms AutoApply + 800ms 防抖落盘；Dock 固定应用列表的增删改也会即时生效。

## 新增设置字段（`AppSettings`）

```text
DockEnabled=false, DockAutoHide=false, DockReserveSpace=true, DockShowRunningApps=true,
DockIconSize=38, DockMagnification=1.55, DockMagnificationRange=141,
DockIconSpacing=9, DockBottomMargin=8, DockPinnedApps=[...],
DockShowRecents=true, DockRecentApps=[...], DockShowAppsEntry=true,
DockShowDownloads=true, DockShowTrash=true, DockBadges=true, DockHideTaskbar=false,

MenuBarEnabled=false, MenuBarShowClock=true, MenuBarShowDate=true,
MenuBarShowBattery=true, MenuBarShowNetwork=true,
MenuBarSolid=false, MenuBarHeight=28, MenuBarOpacity=0.72
```

`NormalizeNonFiniteValues()` 夹取以上数值范围并保证 `DockPinnedApps` / `DockRecentApps` 非 null；`Clone()` 复制列表。

## 代码位置

| 文件 | 作用 |
| --- | --- |
| `Services/DockLayoutMath.cs` | 放大曲线、背景宽度、图标中心、窗口高度、数值规范化（纯函数） |
| `Services/DockApps.cs` | 应用合并规则 `DockEntryBuilder`、窗口列表 / 徽标解析、图标/名称提取、运行中窗口枚举、点击启动/激活/新建窗口/全部最小化/优雅关闭 |
| `Services/DockInstalledApps.cs` | 开始菜单快捷方式枚举（应用库数据源） |
| `UI/DockWindow.xaml(.cs)` | Dock 窗口：逐帧布局、命中测试、自动隐藏、拖拽重排、右键窗口列表、板面菜单、徽标、固定入口、AppBar / 全屏 / 任务栏 |
| `UI/DockAppsWindow.xaml(.cs)` | 应用库窗口（搜索、启动、固定 / 取消固定） |
| `UI/MenuBarWindow.xaml(.cs)` | 顶部菜单栏：当前应用原生菜单镜像与通用回退、徽标系统动作、状态区、实时灵镜岛缺口、悬停切换、液态玻璃、全屏隐藏 |
| `UI/MenuBarWindow.Flyouts.cs` | 状态项面板：后台应用、电池、网络、控制中心、日历；`FlyButton` 等 |
| `Services/MenuBarGapMath.cs` | 实时缺口几何（纯函数 + 单测） |
| `Services/WindowsTaskbarPins.cs` | 读取 Taskband\\Favorites 固定列表（Item ID List → 显示名 / 快捷方式），解析 exe 并按任务栏顺序合并 `DockPinnedApps` |
| `UI/AppBarReservation.cs` | `SHAppBarMessage` 封装（顶部菜单栏 / 底部 Dock 两种边） |
| `UI/GlassMenuStyler.cs` | 新弹出菜单的圆角 + 液态玻璃样式复用 |
| `App.Lifecycle.cs` | `SyncCompanionWindows()` / `ApplyIslandTopReservation()`：创建/关闭配套窗口、保持层级、为灵动岛抵消菜单栏工作区 |
| `SettingsWindow.*` / `SettingsViewModel` | Dock / 菜单栏设置页、四组导航、固定应用列表管理 |
| `tests/WinIslands.Tests/DockTests.cs` | 布局曲线 / 合并规则 / 最近应用 / 徽标解析 / 设置默认值与规范化 |

## 尚未移植的 MacDock 外围功能

Genie 窗口快照变形（D3D11 / DirectComposition）、雨雪特效、台前调度、桌面小组件、Mission Control、
Spotlight、托盘图标宿主（菜单栏右侧仅系统状态，不含第三方托盘图标）、AI 用量、窗口预览扇面（目前是窗口标题列表）、
电池设备电量入口、多显示器副 Dock、点击循环切换窗口 / 关闭标签页等。
