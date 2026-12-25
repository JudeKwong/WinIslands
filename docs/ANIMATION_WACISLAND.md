# 灵动岛展开动效：Wacisland 同源移植

> 来源：[GEORGEWWWU/Wacisland](https://github.com/GEORGEWWWU/Wacisland)（MIT，参考提交 `1cd5c82884da6d2767780f366e689278ed96d1d3`）。
> 参考文件：`src/physics.rs`、`src/island/mod.rs`、`src/island/renderer.rs`、`src/widgets.rs`、`WacDesign.md`。
> 许可证副本：[`licenses/Wacisland-LICENSE.txt`](../licenses/Wacisland-LICENSE.txt)。

本轮把 WinIslands 默认 **Spring** 动效皮肤的卡片展开/收起替换为 Wacisland 的弹簧物理；
`Soft / Elastic / Smooth / Fade` 皮肤与 Reduce Motion 直切保持不变。

## 1. 物理参数（与 Wacisland 默认值一致）

| 项 | 参考实现 | 移植后 |
| --- | --- | --- |
| 宽 / 高 / 圆角弹簧 | 同一个 `Spring`，`k=290`、`bounce=0.34` (`cfg.spring_stiffness / spring_bounce`) | `IslandCardMorph.Width / Height / Radius`，共享刚度与回弹 |
| 阻尼比 | `ζ = 1 − bounce = 0.66` | 同左（`WacislandSpring.SetTuning`） |
| 形变进度 morph 弹簧 | `k × 1.05 = 304.5`、`bounce = 0`（临界阻尼） | `IslandCardMorph.Morph` |
| 收敛阈值 | 几何 `0.05`、morph `0.001` | `WacislandMotion.GeometryTolerance / MorphTolerance` |
| 积分方式 | 阻尼简谐振子解析解，`update(dt, tol)` 低于阈值吸附目标 | `WacislandSpring.Update` 逐式对应 |
| 打断 | `set_target` 只换平衡点，值与速度保留 | `SetTarget` / `IslandCardMorph.SetTargets` 同语义 |

参考测试 `bounce_changes_overshoot_without_changing_the_natural_frequency`
（k=290、bounce=0.34 时峰值过冲 1.06–1.07）在 `WacislandMotionTests` 中逐值复现。

### 用户时长设置

`IslandAnimationDuration`（默认 700ms）沿用：默认值对应时间倍率 1，即与 Wacisland 默认刚度 290 完全一致；
倍率 `s = duration/700 × (低功耗 ? 0.65 : 1)` 通过 `k' = k / s²` 缩放刚度（`WacislandMotion.TimeScaledStiffness`），
因此 300 / 1400ms 仍有原来的快慢手感。

## 2. 几何与圆角

* 宽 / 高目标仍由 WinIslands 自己的布局决定（`ExpandedWidth`、实测展开高度、`CompactWidth/Height`）；
  弹簧只负责从当前值到目标的运动。紧凑态的切歌 / 组件增删 / 推送尺寸变化也走这组弹簧（与参考实现一致）。
* 圆角从「由高度推导」改为**独立圆角弹簧**：目标 `ComputeRuntimeRadius(目标高度)`，
  每帧值按 `[4, min(w,h)/2]` 钳制（`WacislandMotion.ClampRadius`），收尾后回到高度推导值。
  圆角目标值沿用 WinIslands 主题的 `CornerRadius`（默认 33），不改用参考实现的 28。
* 收起时与参考实现一样限制回弹过冲：
  * 宽度 `WidthApproachingFromAbove` 时 `soften_undershoot(value, target, room=5px)`；
  * 高度目标为紧凑态时 `soften_undershoot(value, target, room=3px)`。
* 采样诊断（`--collapse-frames-diag=<dir>`）实测：目标 334×44 的收起过程中，
  宽度最低 330.67px（过冲 3.33px ≤ 5px）、高度最低 41.67px（过冲 2.33px ≤ 3px），随后回到精确目标。

## 3. 内容交接与过渡模糊（morph 驱动）

`morph_t = clamp01(morphSpring.value)`，用于（对应 `WacDesign.md` 与 `renderer.rs`）：

| 曲线 | 公式 | 说明 |
| --- | --- | --- |
| 展开内容 `PanelOpacity` | `smoothstep(0.50, 0.90, morph_t)` | 对应 Wacisland 展开组件面板分支 |
| 紧凑基础区 `CompactOpacity` | `1 − smoothstep(0.05, 0.30, morph_t)` | 基础内容原位淡出，中段留给形状自身 |
| 过渡模糊 `TransitionBlurSigma` | 紧凑侧 `min(morph×11, 9)`、展开侧 `(1−morph)×12`，`smoothstep(0.30,0.68)` 混合，σ≤0.35 视为 0 | 仅在形变途中生效 |

* Spring 皮肤不再对展开内容做额外的缩放 / 视差（`CrossFadeCurves.ContentParallax` 不再参与该路径），
  与参考实现「形状弹簧 + morph 透明/模糊」一致；非 Spring 皮肤的旧 Storyboard 视差保留。
* 过渡模糊用 `ContentGrid.Effect = BlurEffect` 实现：σ 归零即移除 Effect，静止态零开销；
  `PerformanceProfile.PreferReducedEffects`（远程桌面 / 低端 GPU / 省电）时关闭，对应参考实现的
  `performance_mode`。

## 4. 适配差异（结构不同，非参数不同）

Wacisland 的展开面板与紧凑胶囊是同一套绘制元素（媒体封面 / 标题在展开时会原地变形移动）；
WinIslands 的展开内容是独立的 `ExpandedContent` 覆盖层，因此这里只移植了可对齐的部分：
同源弹簧、圆角弹簧、过冲柔化、morph 淡入窗口与过渡模糊 σ。WinIslands 自己的卡片尺寸、
圆角主题与页面结构保持不变。

另外顺手修复了收尾时的窗口贴合问题：展开态收尾现在带 `_cardTargetH * FontScale` 调
`EnsureWindowSizeFits`，带推送 / 媒体时（展开高度 > 215）不再被回退到最小高度而裁切底部内容。

## 5. 代码位置

| 文件 | 内容 |
| --- | --- |
| `src/WinIslands/UI/WacislandMotion.cs` | `WacislandSpring`、`WacislandMotion`（常量 / 曲线）、`IslandCardMorph`（四弹簧编排） |
| `src/WinIslands/UI/IOSSpring.cs` | `SpringTicker` 同时驱动 `IOSSpring` 与 `WacislandSpring`（共享 `CompositionTarget.Rendering` 与 `FrameClock`） |
| `src/WinIslands/UI/IslandWindow.Animation.cs` | `AnimateCardSpring` / `AnimateCompactSizeSpring` / 收尾与模糊写回 |
| `src/WinIslands/UI/IslandWindow.Layout.cs` | `FinalizeCardShape(radiusOverride)`、探针期望圆角 |
| `src/WinIslands/App.Diagnostics.cs` | 诊断文案与形变帧快照 |
| `tests/WinIslands.Tests/WacislandMotionTests.cs` | 弹簧 / 曲线 / 四弹簧编排测试（12 例） |

## 6. 校验

```powershell
$dn = "$env:USERPROFILE\.dotnet\dotnet.exe"
& $dn test tests/WinIslands.Tests/WinIslands.Tests.csproj -c Debug -f net10.0-windows10.0.19041.0
# 1163 / 1163 通过（含新增 WacislandMotionTests 12 例）
```

带窗口的手工诊断（隔离 AppData，不污染用户配置）：

```powershell
$exe = 'src\WinIslands\bin\Debug\net10.0-windows10.0.19041.0\WinIslands.exe'
$env:WINISLANDS_APPDATA = "$env:TEMP\winisland-anim-appdata"
& $exe --collapse-frames-diag="$env:TEMP\winisland-anim-diag"
& $exe --roundtrip-diag="$env:TEMP\winisland-anim-roundtrip"
```

* `--collapse-frames-diag`：逐帧圆角三消费者与弹簧值一致，1.5s 采样通过；并输出 `morph-*.png` 形变快照。
* `--roundtrip-diag`：5 轮展开/收起 + 快速打断 + Reduce Motion 全部通过。
