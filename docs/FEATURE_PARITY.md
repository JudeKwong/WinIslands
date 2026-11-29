# Windows / macOS 功能矩阵

> 目标：Windows 与 macOS 共用同一套产品心智，但尊重两个系统的能力边界。
> **长期硬性要求：所有 macOS 功能都必须兼容 macOS 11 (Big Sur) 及以上。**
> 现代通道使用 `net10.0 + Avalonia 12`（macOS 12+），兼容通道使用 `net7.0 + Avalonia 11`（macOS 11+）。

图例：✅ 已支持 · 🟡 部分支持 / 有差异 · ⛔ 暂未支持

## 核心体验

| 能力 | Windows | macOS 12+ | macOS 11 | 说明 |
| --- | :---: | :---: | :---: | --- |
| 灵动岛收起 / 展开 / 悬停 / 滚轮切页 | ✅ | ✅ | ✅ | 共享交互模型与动效参数 |
| 媒体信息与播放控制 | ✅ | ✅ | ✅ | Windows 走 SMTC + Cider；macOS 走 Music.app / Spotify AppleScript + Cider |
| 专辑封面与缓存上限 | ✅ | ✅ | ✅ | macOS 使用 `ArtworkCache` LRU，默认 256 MB，可配置 |
| 本地 LRC / 增强 LRC / TTML / 在线歌词 | ✅ | ✅ | ✅ | 共用 `LyricsService` 与解析器 |
| 逐字高亮、双语、时间微调 | ✅ | ✅ | ✅ | macOS 使用 Avalonia 卡拉 OK 文本 |
| 可视化逐字歌词编辑器 | ✅ | ✅ | ✅ | 两端均支持导入 LRC / TTML / 纯文本、逐行与逐字打轴、实时预览、导出增强 LRC / TTML；macOS 版本仅用 Avalonia 11 可用 API |
| 通知卡片、队列、按钮与进度 | ✅ | ✅ | ✅ | macOS 推送卡片由本地 API 驱动 |
| 系统通知 | ✅ | ✅ | ✅ | macOS 使用 `/usr/bin/osascript display notification`，兼容 Big Sur |
| 通知历史 | ✅ | ✅ | ✅ | Windows 保留 20 条；macOS 保留 50 条，同 Id 心跳只更新不重复，设置页可全部已读 / 清空（会话内、不落盘，保护隐私） |
| 勿扰模式 | ✅ | ✅ | ✅ | 支持手动与时间段 |
| 上岛本地 API（HTTP / WebSocket） | ✅ | ✅ | ✅ | macOS 默认仅监听 127.0.0.1，可配 Token |
| 全局快捷键 | ✅ | ✅ | ✅ | macOS 使用 Carbon `RegisterEventHotKey`，Big Sur 可用 |
| 多显示器 / 高 DPI / 多窗口岛 | ✅ | ✅ | ✅ | macOS 每个屏幕一个岛窗口，隐藏/最小化时降频轮询 |
| 主题与深浅色 | ✅ | ✅ | ✅ | macOS 支持深浅色、19 种皮肤预设、自定义强调色、圆角与主题包布局尺寸；macOS 11 使用同一实现 |
| 开机自启 | ✅ | 🟡 | 🟡 | macOS 需用户在“登录项”中授权，应用内仅提供引导 |
| 本地化（中 / 英） | ✅ | 🟡 | 🟡 | macOS 设置页以中文为主，英文文案持续补齐 |

## 组件与信息

| 能力 | Windows | macOS 12+ | macOS 11 | 说明 |
| --- | :---: | :---: | :---: | --- |
| 时间 / 日期 / 农历 / 节气 | ✅ | ✅ | ✅ | macOS 使用系统区域格式 |
| 天气（当前、体感、湿度） | ✅ | ✅ | ✅ | Open-Meteo，无 API Key |
| 天气（逐小时、AQI、日出日落） | ✅ | ✅ | ✅ | macOS 展开态展示 7 小时预报、AQI / PM2.5、日出日落；单项失败不影响当前天气 |
| 多城市天气轮播 | ✅ | ✅ | ✅ | 城市用逗号 / 顿号 / 分号分隔，最多 8 个，每分钟轮换 |
| CPU / GPU / 内存 / 磁盘 / 网络 / 电量组件 | ✅ | 🟡 | 🟡 | macOS 已实现 CPU / 内存走 Mach `host_statistics`、网络走 `getifaddrs`、磁盘走 `DriveInfo`、电量走 `pmset`、GPU 走 `ioreg`；空闲/播放分别开关，默认关闭、按需采样；待 macOS 11 实机验证 GPU 与电量输出差异 |
| 剪贴板历史 | ✅ | ⛔ | ⛔ | macOS 需处理系统剪贴板隐私提示 |
| 日历 / 待办 | ✅ | ⛔ | ⛔ | Windows 已有 ICS 解析 |
| 快速启动器（计算器 / 单位换算 / 窗口切换 / 剪贴板） | ✅ | ✅ | 🟡 | macOS 已支持应用搜索、算式求值、单位换算、剪贴板搜索与窗口/应用切换；窗口枚举走 osascript，未授权辅助功能时自动降级为 lsappinfo 应用列表；待 macOS 11 实机视觉验收 |

## 集成与生态

| 能力 | Windows | macOS 12+ | macOS 11 | 说明 |
| --- | :---: | :---: | :---: | --- |
| 手机 Web App / 6 位配对 / 设备 Token | ✅ | 🟡 | 🟡 | macOS 已把 `MobileWebApp` + 配对码 / 设备 Token 移植到 Core 并接入设置页；待 macOS 实机联调 |
| MQTT / Webhook / Home Assistant | ✅ | 🟡 | 🟡 | macOS 已把 `IntegrationsService`（Webhook HMAC / MQTT / HA Discovery）移植到 Core 并接入设置页；待实机联调 |
| 插件系统（进程隔离 / 清单校验） | ✅ | 🟡 | 🟡 | macOS 进程隔离运行、设置页启用/停用/重启/导入/导出、紧凑/空闲/展开态组件胶囊条均已接入；已按 `show_when_idle` / `show_when_playing` 与组件开关过滤；组件的图片、强调色、进度条与两列换行已与 Windows 对齐，待 macOS 11 实机验证 |
| 插件市场（评分 / 更新 / 发布者签名 / 一键安装） | ✅ | 🟡 | 🟡 | macOS 已移植官方索引、HTTPS、SHA-256、发布者签名校验与安装/更新 UI，双目标构建通过；待 macOS 11 实机验证 |
| 主题市场 | ✅ | 🟡 | 🟡 | macOS 已实现官方主题索引、SHA-256 + 白名单校验、应用主题并立即刷新岛体颜色/圆角/尺寸；待 macOS 11 实机验证 |
| Stream Deck 插件 | ✅ | 🟡 | 🟡 | 清单已声明 Windows 10+ 与 macOS 11+；两端复用同一 HTTP / WebSocket API，剪贴板动作在 macOS 用系统 `/usr/bin/pbpaste`，并提供 `install.sh`（`ditto` 到用户 Plugins 目录）；待 macOS 11 实机验收 |
| PowerShell 模块 | ✅ | 🟡 | 🟡 | 复用同一 HTTP API，纯 `Invoke-RestMethod` 实现、不依赖 Windows API；macOS 11 用 PowerShell 7（安装到 `~/.local/share/powershell/Modules/`）；待 macOS 11 实机联调 |
| 自动更新 | ✅ | 🟡 | 🟡 | macOS 支持启动时可选检查 + 设置页手动检查 + 岛内提示；下载安装仍跳转 GitHub Releases |

## 性能与稳定性

| 能力 | Windows | macOS 12+ | macOS 11 | 说明 |
| --- | :---: | :---: | :---: | --- |
| 空闲不跑渲染循环 / 后台降频 | ✅ | ✅ | ✅ | Windows 无动画时停表；macOS 全部岛窗口隐藏或最小化时轮询降到 5s / 10s，播放进度表仅播放时运行 |
| 电池 / 系统省电模式降级 | ✅ | 🟡 | 🟡 | Windows 电池供电或 Battery Saver 时动画 30 FPS、隐藏轮询 10 秒、昂贵采样隔秒并关闭壁纸模糊；macOS 用 `pmset -g batt` 每 30 秒后台检测电池供电，自动把进度轮询降到 500 ms、时钟降到 3 s，设置内可关闭（`AutoLowPowerOnBattery`），全部 API 兼容 macOS 11，待 macOS 11 实机验证 |
| 封面按显示尺寸解码 + 缓存上限 | ✅ | ✅ | ✅ | Windows `DecodePixelWidth`；macOS `Bitmap.DecodeToWidth`（256px，2× Retina），磁盘缓存 LRU 默认 256 MB |
| 日志总量治理 | ✅ | ✅ | ✅ | 单文件 5 MB 轮转、30 天清理、目录总量 50 MB 上限；崩溃转储循环保留最近 3 份 |
| 插件资源治理 | ✅ | 🟡 | 🟡 | Windows 用 Job Object 硬限制内存 512 MB、CPU 单核 50%、禁止子进程；macOS 兼容通道用进程树强杀 + 超时 + 输出上限 + 启动错峰（100 ms，最多 2 s）+ 连续失败 2x/4x/8x 退避与 8 次后自动暂停；无 Job Object 等硬内存/CPU 上限；岛隐藏时暂停插件定时运行，恢复后按原间隔重新排程 |
| 多屏 / DPI 热插拔 | ✅ | ✅ | ✅ | 显示器拓扑不变时只重定位不重建窗口；DPI 变化就地重算尺寸与外观 |
| 冷启动基准与预算门禁 | ✅ | 🟡 | 🟡 | Windows 有 `--startup-benchmark` 与 CI 性能预算；macOS 提供 `--startup-benchmark` 与 `macos/tools/bench_startup.py`（默认 12s / 350 MiB），CI 在打包 macOS 11 包后自动运行并上传报告（informational，托管 runner 图形会话不稳定） |
| 后台服务延迟启动 | ✅ | ✅ | ✅ | 首帧后再启动插件、上岛 API、日历、RSS / 邮件等非关键服务 |

## macOS 11 兼容性基线

| 项目 | 状态 |
| --- | --- |
| `net7.0` 兼容通道可构建 | ✅ |
| `net10.0` 现代通道可构建 | ✅ |
| `LSMinimumSystemVersion = 11.0` | ✅ |
| 每个 Mach-O 最低系统版本检查 | ✅ |
| 发布资产 `macos11-x64.zip` / `macos11-arm64.zip` | ✅ |
| 官网页面对 macOS 11 包的说明 | ✅ |
| 兼容通道不使用 macOS 12+ 专属 API | ✅ 由 `MacOS11CompatibilityTests` 守护 |

## Mac 端待补齐（按优先级）

1. **P1**：macOS 11 实机验证插件市场、主题市场、主题皮肤与展开态布局（代码已实现并通过双目标构建）。
2. **P1**：插件组件在紧凑区 / 空闲区的渲染。
3. **P2**：手机 Web App、MQTT / Webhook / HA Discovery 的 macOS 实机联调（代码已接入 Core，尚未实机验证）。
4. **P2**：通知历史落盘（可选开关）与按应用 / 时间清理。
5. **P2**：系统状态与快速启动器的 macOS 11 实机验证（采样器与面板代码已完成，双目标构建通过）。
6. **P3**：自动更新下载安装（当前仅检查 + 打开发布页）。
