# 液态玻璃（Liquid Glass）实现说明

灵动岛卡片的背景材质可选「液态玻璃」：玻璃会**折射**它背后的桌面实时画面，边沿带一点色散和一条高光，
而不是一层固定的半透明底。材质与逐像素数学移植自 [Atrium Desktop](https://github.com/wynter-yaxley/atrium-desktop)（MIT）。

## 1. 开关与参数

外观模式是三选一，设置窗口与右键菜单共用同一个状态（`AppSettings.LiquidGlassMode`）：

| 模式 | 取值 | 效果 |
| --- | --- | --- |
| 关闭 | `Off` | 回到改动前的不透明胶囊，不抓屏、不占 CPU |
| 通透 | `Liquid` | 几乎全透的中心 + 宽边沿强透镜 + 可见色散（Atrium 的 liquid 预设，默认透明度 0.97） |
| 磨砂 | `Frosted` | 更实的底色、弱折射、强模糊 |

- 设置入口：**设置 → 外观 → 液态玻璃**，单选后保存即生效。
- **自定义参数**：同一处有一个「自定义参数」勾选框，勾上后用下面那组逐项数值覆盖所选质感的预设值；
  不勾时完全跟随预设。设置页里给的是滑块（透明度 / 模糊 / 折射 / 边沿 / 色散 / 高光），
  旁边有「恢复默认参数」按钮（把六项重置为当前所选质感的预设值），也可以直接改 `settings.json` 的 `LiquidGlass*` 字段。
- 快捷入口：右键灵动岛 → **液态玻璃** 子菜单，勾选即生效并立刻写盘；两处勾选状态实时一致。
- 配置项在 `%APPDATA%\WinIslands\settings.json`：

| 字段 | 默认 | 含义 |
| --- | --- | --- |
| `LiquidGlassMode` | `Liquid` | `Off` / `Liquid` / `Frosted`（旧版的 `Custom` 会回落到 `Liquid`） |
| `LiquidGlassUseCustomParameters` | `false` | 勾上后启用下面这组数值覆盖预设 |
| `LiquidGlassTransparency` | `0.97` | 0 = 全染色，1 = 全透明 |
| `LiquidGlassBlur` | `0.10` | 0 = 清晰背景，1 = 完全磨砂（默认偏清晰） |
| `LiquidGlassRefraction` | `30` | 边沿最大折射位移（DIP） |
| `LiquidGlassEdge` | `24` | 折射边沿宽度（DIP） |
| `LiquidGlassDispersion` | `0.30` | 色散：三条彩色通道位移的相对差 |
| `LiquidGlassHighlight` | `0.80` | 边沿高光强度 |
| `LiquidGlassShadow` | `0` | 投影强度（见下） |
| `LiquidGlassTint` | `#FFFFFF` | 染色 |

`Liquid` 的数值以 Atrium 的原始预设为底，其中透明度上调到 0.97、模糊下调到 0.10（更通透、更清晰）；
`Frosted` 是按同一套量纲取的保守磨砂值，不是逐字复制。
`LiquidGlassShadow` 在灵动岛上默认 0：Atrium 的面板给形状留了 14 DIP 的投影空间，
卡片式的灵动岛没有这个空间，留白为 0 时投影只会在边缘压出一道黑边。

## 2. 一帧是怎么画出来的

`src/WinIslands/Glass/`：

1. `DesktopBackdropCapture`：`BitBlt` 抓卡片所在的那块屏幕（物理像素，约 400×72），
   写进 `GlassBackdrop` 的第 0 级。窗口先设 `WDA_EXCLUDEFROMCAPTURE`，抓到的才是「背后的桌面」；
   拿不到这个权限就不启用玻璃（否则会把灵动岛自己折进去）。
2. `GlassBackdrop.BuildMips`：逐级减半的盒式滤波 mip 链，供着色器按「模糊档位」采样。
3. `GlassCompositor.DrawOverlay`：`glass.hlsl` 的 CPU 移植。每个像素：
   - 用解析 SDF（`CornerProfile`，直边与圆角曲率连续）求到形状边界的距离；
   - 边沿按圆形透镜截面 `1 − √(1 − t²)` 做位移，R/G/B 分别用 `1±Dispersion` 采样 → 色散；
   - 模糊档位在 mip 链上取 5 个采样抹平盒式滤波的方形纹理；
   - 提亮（vibrancy）、混染色、加边沿高光与内侧柔光、压一圈暗；
   - 输出预乘 BGRA。
4. `LiquidGlassLayer`：把结果写进 `WriteableBitmap` 按 1:1 铺满卡片。

卡片最底层是 `IslandWindow.xaml` 里的 `<glass:LiquidGlassLayer x:Name="GlassSurface"/>`，
尺寸跟随 `Card`，圆角跟随 `Card` 的运行时裁剪半径（`_cardClip.RadiusX`），所以展开/收起、
拖动、多显示器缩放都不需要额外几何代码。

## 3. 右键菜单

右键菜单（灵动岛与托盘共用 `MenuStyle.xaml`）跟随同一个外观模式，但它是独立的 Popup 窗口，
所以由 `src/WinIslands/UI/MenuGlass.cs` 单独接管：

1. 菜单打开后，取 Popup 自己的 `HwndSource`，对这个窗口调用 `WDA_EXCLUDEFROMCAPTURE`；
   拿不到句柄或排除失败就**不启用**玻璃，菜单保持原来的不透明外观。
2. 启用时给模板里的 `LiquidGlassLayer`（`MenuGlassSurface`）一份菜单材质，并把底板
   （`MenuFrame`）的背景换成 30% 的主题色覆盖层：玻璃负责折射、高光与边沿，覆盖层负责文字对比度。
3. 菜单关闭时立刻还原底色、还原投影效果、并把窗口放回屏幕捕获——菜单不会在截图或录屏里留一块黑洞。
   Popup 的句柄每次打开都要重新取，主题切换会重建模板，缓存旧句柄或旧图层都会画到已经脱离的视觉树上。

菜单材质比卡片实一档（`GlassMaterials`，`GlassSurfaceKind.Menu`）：

| 参数 | 菜单取值 | 原因 |
| --- | --- | --- |
| Transparency | ≤ 0.62 | 再透，浅色壁纸上的文字就压不住 |
| Blur | ≥ 0.70 | 背景永远是糊的，不与壁纸细节打架 |
| Refraction / Edge | ≤ 22 / 18 DIP | 菜单小，大数值会翻折出重复纹理 |
| Dispersion | ≤ 0.20 | 细字上不出现彩虹描边 |
| Tint | 跟随主题（深 `#1C1C22` / 浅 `#F7F8FC`） | 62% 的白色染色会把深色菜单冲成白纸 |

勾了「自定义参数」时，六项数值先应用到菜单，再被上表夹住；灵动岛卡片不受这些上限影响。
菜单抓屏失败会在打开约 0.5 秒后被发现，并回退到不透明外观，日志里带 `MenuGlass:` 前缀。

外观模式的三个选项直接平铺在菜单里（`液态玻璃：关闭 / 通透 / 磨砂`），不再用二级菜单：
`MenuStyle.xaml` 的 `MenuItem` 模板没有二级 Popup，子菜单本来就打不开；平铺后每一项都能点，
也和设置窗口里的三选一保持一致。

## 4. 设置窗口

设置窗口是整窗大小的文字表面，走同一套外观模式，但代价与取舍和卡片不同：

- 窗口改成**分层窗口**（`AllowsTransparency="True"`），最底层是 `GlassSurface`（圆角 24）。
  分层窗口没有 DWM 的圆角与阴影，所以内容层自己按 23 圆角裁一次（`SettingsWindow.Glass.cs`），
  四角才不会漏出方形底色。代价是文字从 ClearType 变成灰度抗锯齿、整窗走软件合成。
- 材质走 `GlassSurfaceKind.Settings`：透明度 ≤ 0.30、模糊 ≥ 0.85、折射 ≤ 26、边沿 ≤ 22、色散 ≤ 0.15，
  染色跟随主题；根边框再压一层 25% 主题色（`WindowBgBrush`），保证长段正文与 12px 次要文字都够对比度。
- 整窗 790×720 的抓屏比卡片大一个量级，静止帧率降到 10fps（`LiquidGlassLayer.IdleFrameIntervalMs`）；
  桌面不动时依旧靠稀疏哈希整帧跳过，不再合成。
- 设置窗口每次打开都会新建一个图层，关闭时必须 `Dispose()`（`LiquidGlassLayer` 现在实现 `IDisposable`），
  否则每开一次就漏一份 DIB 与 DC。
- 模式为「关闭」、拿不到排除权限、或抓屏失败（打开约 0.7 秒后复查）：根边框回到 `WindowBgBrush` 实色底板，
  日志里带 `LiquidGlass: 设置窗口…` 前缀。

## 5. 性能与回退

- 只抓卡片那么大一块：静止时 20 fps，卡片尺寸变化后 700 ms 内 60 fps。
- 抓到的画面与上一帧稀疏哈希一致时直接跳过 mip 与逐像素合成（桌面不动就不耗 CPU）。
- 420×96 一帧的 CPU 合成约 3~5 ms（单核的百分之几）。
- 抓屏失败 / 无法排除出捕获 / 尺寸异常：图层停摆并写日志，卡片原来的底色接管，视觉无损回退。

## 6. 与 Atrium 的差异

保留：`glass.hlsl` 的折射、色散、vibrancy、染色、rim 高光、内侧柔光、sheen、明暗带、
连续圆角、`GlassParams → GlassSpec` 的参数映射（`BlurLod = 1 + 4.5·Blur + log2(scale)`、
`BlurMix = min(1, 4·Blur)`、`TintMix = 1 − Transparency`）。

去掉（灵动岛用不到）：Dock 的上浮波峰（`Wave`）、标签尾巴（`Tail`）、多块玻璃熔化（`PartRect`/`smin`）、
按压涟漪（`Ripple`）、DirectComposition 交换链与 D2D 覆盖层。

替换：抓屏从 DXGI Desktop Duplication + 整屏 ROI 换成 GDI `BitBlt` 一块矩形；
呈现从 DirectComposition 交换链换成 WPF `WriteableBitmap`。
