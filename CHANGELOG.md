# WinIslands 更新日志

本页保留最近一个版本的完整说明；历史版本按次要版本归档，见文末索引。

## WinIslands 3.2.3 Beta 2（测试版 / Beta）
### 更新内容

- 🧊 重新设计的液态玻璃材质：设置、首次引导、插件管理、插件市场、主题市场、插件配置、快捷启动器、迷你播放器和媒体源检查窗口统一采用通透玻璃表面
- 🔍 玻璃材质包含 10px 壁纸模糊、低频噪声折射、主题着色、饱和度增强、1px 渐变内高光与顶部光泽，背景会随壁纸和系统主题变化
- 🪞 修正玻璃采样：模糊的滑动窗口此前会把纹理拉向窗口左上角的暗色背景，导致玻璃整体发灰、失去通透感；现在颜色与明暗都会如实跟随壁纸
- 🔭 折射改为镜片式分布：面板中部保持轻微弯曲，靠近边缘的 44px 内逐渐增强，既保留玻璃厚度感，也不会把壁纸扭成哈哈镜
- ♿ 遵循系统无障碍设置：关闭 Windows「透明效果」或开启高对比度时，玻璃自动降级为不透明主题面板，并实时响应设置变化
- 🪟 玻璃层不参与鼠标命中测试，所有按钮、输入框和列表的点击区域保持原样；拖动或缩放窗口时使用缓存节流，避免逐帧重绘；大尺寸壁纸按 2048 宽解码，控制内存占用
- ⚫ 灵动岛紧凑态与展开态继续保持纯黑外观，不叠加玻璃材质；歌词悬浮窗与全屏封面同样保持原有深色样式
- 🎨 深色与浅色主题分别提供对应的玻璃着色和可读性蒙层，文字、图标与分隔线保持足够对比度

### 校验

- Debug / Release 编译 0 错误；单元测试 1121/1124 通过，3 个失败为本机 HttpListener 环境限制的既有用例
- 使用合成壁纸离线渲染玻璃纹理，逐项校验模糊亮度、折射分布、主题着色与面板文字可读性

## WinIslands 3.2.3 Beta 2 (Beta)
### What's New

- 🧊 Redesigned liquid-glass material across Settings, onboarding, plugin manager, plugin market, theme market, plugin configuration, quick launcher, mini player and media-source check windows
- 🔍 The surface combines a 10px wallpaper blur, low-frequency refractive distortion, theme tinting, vibrancy, a 1px gradient inner rim and a soft top sheen, and follows wallpaper and system-theme changes
- 🪞 Fixed backdrop sampling: the blur's sliding window used to drag every texture towards the dark top-left padding, which greyed out the whole pane and killed the sense of depth; the glass now keeps the wallpaper's true colour and brightness
- 🔭 Refraction follows a lens profile: a gentle bend in the middle of the pane, ramping up to full strength within 44px of the rim, so the glass reads thick without warping the wallpaper
- ♿ System accessibility preferences are honoured: turning Windows transparency effects off or enabling high contrast swaps the material for an opaque theme panel, live
- 🪟 The glass layer is hit-test transparent, so every button, input and list keeps its original click target; backdrop sampling is throttled during drag and resize, and large wallpapers are decoded at a bounded width to keep memory use in check
- ⚫ The compact and expanded island keep their solid black look with no glass layer; the lyric overlay and full-screen cover also keep their existing dark styling
- 🎨 Light and dark themes get separate tint and legibility layers so text, icons and dividers stay readable

### Verification

- Debug / Release builds completed with 0 errors; 1121/1124 tests pass, with the 3 failures being pre-existing cases limited by the local HttpListener environment
- The glass texture was rendered offline over a synthetic wallpaper to check blur brightness, refraction distribution, tinting and on-panel text contrast

## WinIslands 3.2.2（正式版 / Stable）
### 更新内容

- 🗂️ 设置结构重排：取消独立的“事件”页，原有选项按用途归入更合适的页面，左侧导航更短、更直观
- 🌙 新增“勿扰”页：手动勿扰、定时勿扰、当前状态、一键切换、起止时间与白名单集中在一页，打开即可完整看到
- 🔔 通知页扩展：蓝牙与设备连接、来电与消息检测、断网与磁盘提醒、日历与 RSS 订阅、邮件提醒统一收进“通知”页的可折叠分组
- 🔊 音量临时提示并入“通用”页，与低电量、充电、键盘提示等瞬时提示集中在一起
- 🎵 “Cider”并入“歌词”页：启用开关、端口与 API Token 集中在歌词来源下方，不再单独占用一个导航页
- 🖼️ “媒体信息展示”并入“媒体”页：展示开关、展开页分区、卡片样式与说明文字跟媒体来源放在一起
- 🧭 “关于”移到设置导航最后，导航项由 15 项精简为 13 项，顺序与右侧页面完全一致
- 🔍 修复设置搜索框：输入框为空且获得焦点时不再显示“搜索设置…”占位文字，光标不再与提示文字重叠
- 🔎 搜索别名同步更新：在媒体页可搜到“媒体信息展示/封面/进度条/控制按钮”，在歌词页可搜到“Cider/Token/端口/API”
- 🌐 新增页面与分组名称已同步简中、英文、繁中、日文、韩文，所有开关、绑定与后端行为保持不变

### 校验

- Release 编译 0 错误；Windows 1121/1124 通过（3 项局域网鉴权用例因测试宿主不支持 HttpListener 无法运行）；本地化用例 9/9 通过；设置窗口冒烟测试通过（13 个页签与 13 个导航项一一对应、Cider 控件位于歌词页、媒体信息控件位于媒体页、关于为最后一项、逐页切换无异常）

## WinIslands 3.2.2 (Stable)
### What's New

- 🗂️ Settings reorganized: the standalone Events page is gone and its options now live on the pages they belong to, so the left navigation is shorter and clearer
- 🌙 New Do Not Disturb page: manual DND, scheduled DND, live status, one-click toggle, start/end hours and the allowlist are all on one screen
- 🔔 Notifications page expanded: Bluetooth and device connections, call/message detection, network and disk alerts, calendar/RSS subscriptions and mail alerts are grouped as collapsible cards
- 🔊 Volume overlay settings moved to General, next to the low-battery, charging and keyboard overlays
- 🎵 Cider settings now live on the Lyrics page: enable switch, port and API token sit right under the lyric source options instead of taking a whole navigation entry
- 🖼️ Media info display now lives on the Media page: the display switch, expanded-page sections, card style and notes sit next to the media source settings
- 🧭 About moved to the very end of settings navigation; navigation shrinks from 15 entries to 13 and matches the page order exactly
- 🔍 Settings search fixed: the 'Search settings...' watermark no longer shows while the empty box has focus, so the caret and hint text no longer overlap
- 🔎 Search aliases updated: the Media page matches media info/artwork/progress/controls, the Lyrics page matches Cider/token/port/API
- 🌐 New page and group names are localized in Simplified Chinese, English, Traditional Chinese, Japanese and Korean; every switch, binding and backend feature is unchanged

### Verification

- Release build completed with 0 errors; 1121/1124 Windows tests passed (3 LAN-auth cases cannot run because the test host does not support HttpListener); localization tests passed 9/9; settings-window smoke test passed (13 tabs match 13 nav entries, Cider controls on the Lyrics page, media-info controls on the Media page, About last, every page switches without exceptions)

## WinIslands 3.2.1（正式版 / Stable）
### 更新内容

- 🛠️ Windows 稳定性：新增崩溃历史、安全模式与延迟重启助手；界面连续无响应会触发恢复重启，更新器也能正确识别新版 `-for-Windows` 安装包
- 🍎 macOS 稳定性：新增界面卡死 watchdog 与插件进程树资源守卫，超过 512 MB 或持续占满单核 50% 会立即结束插件进程
- 📥 macOS 更新：应用内可选择对应芯片的 DMG，下载完成后校验文件大小与 SHA-256，再交给系统安装
- ♿ 可访问性与本地化：常用控件补齐屏幕阅读器名称和帮助文本，支持减少动态效果；macOS 设置页可在中文与 English 之间即时切换
- 🧰 质量保障：新增像素级视觉回归测试与 macOS 11 验收清单；发布前通过 Windows 1096/1096、macOS Core 386/386 测试，合并覆盖率 35.69% 行 / 27.35% 分支
- 📦 分发与官网：新增 winget 与 Homebrew 清单；官网自动识别当前平台与架构并推荐下载，更新日志支持搜索和中英文切换
- 🧹 维护工具：新增本地构建产物清理脚本，支持预演模式，只清理构建缓存与旧发布包，不触碰源码和当前正式版资产
- 🔔 设备连接通知：重写蓝牙与外接设备监控，改用 Windows 原生枚举（SetupAPI / bthprops），修复部分系统上蓝牙连接不提示的问题；新增任意 USB 外设、U 盘、移动硬盘的连接与移除提示，并可在设置中单独开关
- ⚡ 通知体验：蓝牙连接卡片不再等待电量读取（最多等 800 ms，读不到就只显示设备名），避免通知看起来没弹出来

### 校验

- Release 编译 0 错误；Windows 1121/1124 通过（3 项局域网鉴权用例因当前测试宿主不支持 HttpListener 无法运行，应用内实际监听已由运行日志确认正常），macOS Core 386/386 全部通过；合并覆盖率 35.69% 行 / 27.35% 分支。macOS 11 真机项目按仓库验收清单执行，不在无真机环境虚报通过。

## WinIslands 3.2.1 (Stable)
### What's New

- 🛠️ Windows stability: added crash history, safe mode and a delayed restart helper. Repeated UI unresponsiveness now triggers recovery restart, and the updater recognizes the current `-for-Windows` installer asset
- 🍎 macOS stability: added a UI hang watchdog and a plugin process-tree resource guard that stops a plugin immediately after it exceeds 512 MB or sustains 50% of one CPU core
- 📥 macOS updates: the app can select the DMG for the current chip, verify file size and SHA-256 after download, and then hand it to the system installer
- ♿ Accessibility and localization: common controls now expose screen-reader names and help text, reduced motion is supported, and the macOS Settings window switches instantly between Chinese and English
- 🧰 Quality: added pixel-level visual regression tests and a macOS 11 QA checklist. Release validation passed 1096/1096 Windows tests and 386/386 macOS Core tests, with 35.69% line / 27.35% branch combined coverage
- 📦 Distribution and website: added winget and Homebrew manifests. The website detects the current platform and architecture, while release notes support search plus Chinese/English switching
- 🧹 Maintenance: added a local build-artifact cleanup script with dry-run support that only removes build caches and old release bundles, never source files or current release assets
- 🔔 Device notifications: rewrote the Bluetooth and external-device monitors on top of native Windows enumeration (SetupAPI / bthprops), fixing missing Bluetooth alerts on affected systems. New connect/remove toasts cover any USB peripheral, USB drive or portable SSD, each with its own on/off switch in Settings
- ⚡ Notification timing: the Bluetooth card no longer waits for a battery read (at most 800 ms; falls back to the device name), so it never looks like the toast failed

### Verification

- Release builds completed with 0 errors; 1121/1124 Windows tests passed (3 LAN-auth cases cannot run because the test host does not support HttpListener; real in-app listening is confirmed by the runtime log), and 386/386 macOS Core tests passed; combined coverage is 35.69% lines / 27.35% branches. macOS 11 physical-device checks follow the repository QA checklist and are not claimed as passed from a non-macOS host.

---
## WinIslands 3.2.0（正式版 / Stable）
### 更新内容

- 🔋 **macOS 电池自动低功耗**：`pmset -g batt` 每 30 秒在后台检测电池供电，自动把播放进度轮询降到 500 ms、时钟降到 3 s，设置内可关闭；子进程不在 UI 线程、兼容 macOS 11
- 🧰 **macOS 插件失败退避**：插件启动按 100 ms 错峰（最多 2 秒）；连续失败按 2x / 4x / 8x 退避，8 次后自动暂停并提示，成功一次自动恢复
- 🎛️ **Stream Deck 支持 macOS 11**：清单新增 macOS 11+，剪贴板动作改用系统自带的 `pbpaste`，并提供 `install.sh`
- 🛡️ **macOS 11 全量守护**：新增仓库级扫描测试，`macos/src` 中任何文件引入 macOS 12+ 专属 API 都会让 CI 失败
- ⚡ **省电只暂停定时插件**：修复设置了 `interval_seconds` 的插件在 Battery Saver 下连启动那一次也被跳过的问题；现在启动运行始终保留，只有定时触发在省电期间推迟，且由 `ShouldDeferPluginRun` 统一判定并补了单元测试
- 🧊 **移除毛玻璃与液态玻璃**：设置、首次引导、媒体源检查、右键菜单、托盘菜单和手机 Web App 全部恢复普通实色背景，移除背景采样、模糊、折射与半透明玻璃层；按钮、文字和描边在高 DPI 下保持清晰完整
- 💾 **设置与主题包异步落盘**：设置窗口防抖保存改用 `SettingsService.SaveAsync`，主题包导入导出新增 `ReadFileAsync` / `WriteFileAsync`；落盘串行化并统一锁顺序，避免 UI 线程同步文件 IO 与并发写坏配置
- 📈 **本机性能实测通过**：win-x64 自包含发布版 44.7 MiB，冷启动 9.7 s / 热启动 4.7 s，工作集 263 MiB、私有内存 150 MiB，`check-performance-budget.ps1` 全部 PASS；2 分钟快速压测无内存或句柄增长
- 🎤 **macOS 逐字歌词编辑器**：托盘与设置页可直接打开可视化编辑器，支持导入 LRC / TTML / 纯文本、逐行与逐字打轴、中英文拆字、实时预览、媒体跳转，并导出增强 LRC / TTML；保存后当前歌曲歌词立即重载，全部 API 均兼容 macOS 11
- 🔔 **macOS 通知历史**：设置页新增通知历史面板，按推送 Id 去重（心跳只更新原记录），最多保留 50 条，支持全部已读与清空；纯托管实现，不落盘以保护隐私
- 🖼️ **macOS 封面按显示尺寸解码**：专辑封面改用 `Bitmap.DecodeToWidth`（256px，覆盖 2× Retina），避免把 3000×3000 原图整张读入内存，单张封面内存占用从数十 MB 降到几百 KB
- 🧹 **日志总量 50 MB 上限**：在 5 MB 分片轮转与 30 天清理之外，新增日志目录总量兜底，按最旧优先删除，长期运行不再撑满磁盘
- 🧰 **插件资源治理**：插件沙箱内存上限收紧到 512 MB，新增 CPU 单核 50% 硬上限（Job Object CPU Rate Control）；多个开机插件按 100ms 错峰启动（最多 2 秒），避免首帧抖动
- 🧪 **macOS 冷启动 / 内存基准**：新增 `--startup-benchmark=<路径>` 诊断模式与 `macos/tools/bench_startup.py`，默认 12 秒 / 350 MiB 门禁，兼容 macOS 11；正常启动零开销
- 🔋 **电池 / 省电模式自动降级**：检测到电池供电或系统 Battery Saver 时，动画上限降到 30 FPS、隐藏状态轮询从 5 秒放慢到 10 秒、系统状态与快捷开关采样隔秒执行并减少非必要视觉效果刷新；接回电源后自动恢复。电源状态缓存 10 秒，不会每秒读取系统状态
- 📥 **下载检测缓存**：下载进行中检测对下载目录的扫描结果缓存 2 秒，目录文件很多时不再每秒同步 stat 整个目录，降低 UI 线程阻塞概率
- 🧵 **UI 线程零磁盘 IO**：歌词编辑器的 LRC / TTML 导入导出、设置导入导出、通知规则导入导出全部改为异步读写，选完文件后的读写不再阻塞界面
- ⚡ **省电模式暂停定时插件**：系统 Battery Saver 开启时跳过定时插件进程（启动时的一次运行保留），接回电源后自动恢复；仅电池供电但未开省电时不受影响
- 🧪 **macOS 启动基准接入 CI**：macOS 按芯片打包后分别运行 `bench_startup.py` 并上传报告，同时修正脚本对真实可执行文件名 `WinIslands` 的解析

- 🔐 **发布签名与公证校验**：配置 Windows 代码签名与 Apple 公证凭据后，Windows 自动验证证书链、签名状态与 RFC 3161 时间戳，macOS 要求公证状态为 `Accepted` 并通过 Gatekeeper；签名与公证报告仅作为构建审计产物保留，不随 Release 发布
- 🧪 **长驻稳定性与冷启动**：新增 `--soak-minutes` 压测模式，持续采样工作集、私有内存、托管堆、线程、句柄与 CPU 并生成 JSON 报告；插件、上岛 API、日历与 RSS/邮件改为首帧后延迟启动，缩短冷启动关键路径
- 🎨 **主题包导入/导出**：外观页可将当前颜色、字体、圆角与布局导出为 JSON，也可导入他人分享的主题包；导入采用严格字段白名单、64 KB 上限、版本与数值范围校验，不接收代码、账号、令牌、URL 或文件路径。
- 🍎 **macOS 11 兼容**：macOS 版统一基于 .NET 7 与 Avalonia 11 构建，应用包 `LSMinimumSystemVersion` 为 11.0，打包前逐个校验全部 Mach-O 的最低系统版本。正式下载按芯片提供 `WinIslands-3.2.0-for-MacOS-Apple-Silicon.dmg` 与 `WinIslands-3.2.0-for-MacOS-Intel.dmg`，每个 DMG 只包含对应芯片的一个 App，二者均支持 macOS 11 Big Sur 及以上
- ✅ **覆盖率门禁**：Windows CI 在测试后采集 Cobertura 覆盖率并强制校验行覆盖率不低于 30%、分支覆盖率不低于 21%；报告缺失、解析失败或低于阈值都会使流水线失败，报告同时作为构建产物上传
- 🍃 **macOS 后台降频**：岛窗口全部隐藏或最小化时，媒体轮询自动从 1s/2.5s 降到 5s/10s，重新显示立即补刷一次；播放进度计时器改为仅在播放时运行，空闲时不再每 200ms 唤醒 UI
- 🖼️ **封面缓存上限**：新增专辑封面磁盘缓存 LRU 淘汰（设置页可设 0–4096 MB，默认 256 MB，0 = 不限制），命中时刷新访问时间，超限后优先清理最久未使用的封面
- 🔔 **macOS 系统通知**：上岛推送可同时发送 macOS 系统通知（走系统自带 `osascript`，兼容 macOS 11+，无额外原生依赖）；同一推送 Id 心跳/进度回写不会重复弹窗，勿扰期间不发
- 🧪 **MQTT 测试稳定化**：修复 MQTT 集成测试的时序竞态（假 broker 不再在后台线程断言），完整 Windows 套件连跑 3 次 959/959 全绿
- 🎵 **媒体轮询策略**：抽出可测试的 `MediaPollingPolicy`，统一处理隐藏、最小化、锁屏、全屏与低电量下的轮询降频，并补齐单元测试
- 🛍️ **插件市场增强**：市场索引支持评分、下载量与 ECDSA 发布者签名校验，安装前展示发布者与信任状态
- 🌦️ **macOS 天气对齐**：展开态新增未来 7 小时逐小时预报、AQI / PM2.5、日出日落与多城市轮播；空气质量或天文接口失败不会影响当前天气，展开高度自适应避免裁切，设置页可逐项关闭详情
- 📚 **功能矩阵与官网发布同步**：新增 Windows / macOS 功能矩阵；官网 Releases 数据与 RSS 可由 GitHub Releases 自动同步

### What's New

- 🧊 **Removed frosted and liquid glass**: Settings, onboarding, the media-source check, context menus, the tray menu and the mobile web app now use plain solid surfaces again. Background sampling, blur, refraction and translucent glass layers are gone, so buttons, text and borders stay crisp at every DPI scale
- 🔋 **macOS battery auto low-power**: `pmset -g batt` is polled on a background thread every 30 s; on battery the progress timer drops to 500 ms and the clock to 3 s, with a Settings toggle. No UI-thread subprocess and no macOS 12+ API
- 🧰 **macOS plugin failure backoff**: startup plugins are staggered by 100 ms (2 s budget); repeated failures back off 2x / 4x / 8x and auto-pause after 8 consecutive failures, resuming after one success
- 🎛️ **Stream Deck on macOS 11**: the manifest now declares macOS 11+, clipboard actions use the system `pbpaste`, and an `install.sh` ships alongside the Windows installer
- 🛡️ **Repo-wide macOS 11 guard**: a new scan test fails CI if any file under `macos/src` introduces a macOS 12+ only API
- 🎤 **macOS per-word lyrics editor**: open the visual editor from the tray or Settings, import LRC / TTML / plain text, time lines and individual words, split CJK / Latin syllables, preview live, seek the player, and export enhanced LRC / TTML. Saving reloads the current song's lyrics immediately, and every API used is available on macOS 11
- 🔔 **macOS notification history**: a new Settings panel records pushes deduplicated by id (heartbeats update the original entry), keeps the latest 50, and supports mark-all-read / clear. Managed-only and never written to disk, so privacy is preserved
- 🖼️ **macOS artwork decoded at display size**: artwork now uses `Bitmap.DecodeToWidth` (256px, enough for 2× Retina) instead of loading a full 3000×3000 bitmap, cutting per-cover memory from tens of MB to a few hundred KB
- 🧹 **50 MB log budget**: alongside 5 MB rotation and 30-day retention, the log directory now has a total-size cap that deletes the oldest files first, so long-running installs cannot fill the disk
- 🧰 **Plugin resource governance**: the plugin sandbox memory cap is tightened to 512 MB and a 50%-of-one-core CPU hard cap (Job Object CPU Rate Control) is applied; startup plugins are staggered by 100 ms (2 s budget) to keep the first frame smooth
- 🧪 **macOS cold-start / memory benchmark**: added a `--startup-benchmark=<path>` diagnostic mode and `macos/tools/bench_startup.py` with 12 s / 350 MiB default budgets, macOS 11 compatible and zero cost in normal launches
- 🔋 **Automatic battery / Battery Saver degradation**: on battery or with Windows Battery Saver enabled, animations cap at 30 FPS, hidden-state polling slows from 5 s to 10 s, system-status and quick-toggle sampling runs every other second, and non-essential visual effects are reduced; everything restores when AC power returns. Power state is cached for 10 s instead of being read every second
- 📥 **Download-detector caching**: the download-folder scan is cached for 2 s, so large Downloads folders no longer block the UI thread with a synchronous stat sweep every second
- 🧵 **Zero disk I/O on the UI thread**: lyrics-editor LRC/TTML import/export, settings import/export and notification-rule import/export now use async reads and writes, so picking a file no longer blocks the interface
- ⚡ **Scheduled plugins pause in Battery Saver**: timed plugin runs are skipped while Windows Battery Saver is on (the startup run is kept) and resume automatically on AC power; plain battery use without Battery Saver is unaffected
- 🧪 **macOS startup benchmark in CI**: the macOS 11 bundle now runs `bench_startup.py` after packaging and uploads the report; the script now resolves the real `WinIslands` executable name

- 🔐 **Release signing and notarization**: when Windows code-signing and Apple notarization credentials are configured, Windows verifies the certificate chain, signature status and RFC 3161 timestamp, macOS requires an `Accepted` notarization and passes Gatekeeper, and signature/notarization reports remain build-audit artifacts and are not published with the release
- 🧪 **Soak testing and cold start**: added a `--soak-minutes` stability mode that samples working set, private memory, managed heap, threads, handles and CPU into a JSON report; plugins, the island API, calendar and RSS/mail now start after the first frame to shorten the cold-start critical path
- 🎨 **Theme pack import/export**: the Appearance page can export colours, typography, corner radius and layout as JSON or import a shared theme pack. Imports use a strict field allow-list, 64 KB cap, schema and range validation, and never accept code, accounts, tokens, URLs or file paths.
- 🍎 **macOS 11 support**: the macOS release now uses .NET 7 + Avalonia 11 throughout, with `LSMinimumSystemVersion` 11.0 and a per-binary Mach-O minimum-version check before packaging. Downloads are split into `WinIslands-3.2.0-for-MacOS-Apple-Silicon.dmg` and `WinIslands-3.2.0-for-MacOS-Intel.dmg`; each DMG contains only the matching app, and both support macOS 11 Big Sur and later
- ✅ **Coverage gate**: Windows CI now collects Cobertura coverage and enforces at least 30% line and 21% branch coverage; missing or unparsable reports and threshold misses fail the pipeline, and the report is uploaded as a build artifact
- 🍃 **macOS background throttling**: when every island window is hidden or minimised media polling drops from 1s/2.5s to 5s/10s and refreshes immediately on show; the playback progress timer now only runs while playing instead of waking the UI every 200ms when idle
- 🖼️ **Artwork cache limit**: LRU eviction for the on-disk artwork cache (configurable 0–4096 MB in Settings, default 256 MB, 0 = unlimited); cache hits refresh the access time and the least-recently-used covers are pruned first
- 🔔 **macOS system notifications**: island pushes can also raise a macOS notification through the built-in `osascript` (macOS 11+ compatible, no extra native dependency); heartbeats/progress updates for the same push id never repeat the banner, and notifications are suppressed during Do Not Disturb
- 🧪 **Stable MQTT tests**: fixed the race in the MQTT integration test (the fake broker no longer asserts on a background thread); the full Windows suite now passes 959/959 three runs in a row
- 🎵 **Media polling policy**: extracted a testable `MediaPollingPolicy` that centralises throttling for hidden, minimised, locked, full-screen and low-battery states, with unit tests
- 🛍️ **Plugin marketplace**: the index now supports ratings, download counts and ECDSA publisher signatures, with publisher and trust state shown before install
- 🌦️ **macOS weather parity**: the expanded island now shows a 7-hour forecast, AQI / PM2.5, sunrise/sunset and multi-city rotation; air-quality or astronomy failures do not hide current conditions, the expanded height adapts to prevent clipping, and each detail block can be disabled in Settings
- 📚 **Feature matrix and website release sync**: added a Windows / macOS feature matrix, and the website release data and RSS feed can now sync automatically from GitHub Releases

---

## WinIslands 3.1.9（正式版 / Stable）
### 更新内容

- 🩺 **运行稳定性**：新增界面健康监测、卡顿与未响应检测、崩溃转储与异常退出保护；启动与后台服务延后初始化，降低首帧卡顿
- 🪟 **展开布局重新设计**：统一各页展开尺寸，歌词字号更紧凑，播放控制固定在底部；顶部时间与设置按钮完整显示；展开 / 收起状态机重写，收起后立即保持圆角，不再出现直角闪烁
- 🖱️ **交互重新设计**：鼠标悬停自动展开并可配置延迟，滚轮在展开页之间切换；切页动画只渲染目标页，不再闪到其他页面；快捷键支持实时冲突检测
- 🔔 **通知重新设计**：通知按队列展示并自动去抖，复制成功显示闪电反馈；过期通知彻底清理，不再残留圆形应用图标；展开模式移除通知历史；支持发送测试通知与规则 JSON 导入导出
- 🧩 **插件体系完善**：插件清单校验与权限提示，支持本地 zip 与 https 网址导入；新增 Hello World 示例、插件模板、开发指南与安全说明；设置页新增插件入口
- 🎵 **媒体与歌词**：支持相对跳转、音量、随机播放与循环模式切换；歌词请求加入本地缓存，多来源切换更稳定，进度条与封面、文字不再重叠
- 🔐 **供应链与发布**：工作流依赖固定到完整 SHA，新增 CodeQL 与 Dependabot；发布生成 CycloneDX SBOM，SHA256SUMS 覆盖 SBOM；新增性能预算门禁、冷启动基准与空闲 CPU 门禁，并为发布产物生成 SLSA 构建来源证明；支持 Windows 签名与 macOS 公证
- 🧹 **功能精简**：移除会议监测与自动勿扰、截图录音提醒、待办、番茄钟、日程与节假日倒计时、剪贴板历史、验证码识别与大文本复制进度提示
- 📚 **文档与社区**：新增安全政策、贡献指南、行为准则、性能预算、供应链验证、发布与回滚文档，以及插件 Issue 模板
- ✅ **质量验证**：Windows 828 项测试全部通过；macOS 核心测试通过；发布版冷启动基准约 3.6 秒、工作集约 314 MiB、私有内存约 141 MiB，均在预算内

## WinIslands 3.1.9 (Stable)
### What's New

- 🩺 **Runtime stability**: added UI health monitoring, hang detection, crash dumps and abnormal-exit protection; startup and background services initialize later to reduce first-frame stalls
- 🪟 **Redesigned expanded layout**: every page shares one expanded size, lyrics are more compact, and playback controls stay pinned to the bottom; the clock and settings button are fully visible; the expand/collapse state machine was rewritten so rounded corners remain immediately after collapse
- 🖱️ **Redesigned interaction**: hover expands the island with a configurable delay, and the wheel switches between expanded pages; page transitions render only the target page and no longer flash another page
- 🔔 **Redesigned notifications**: notifications are queued and debounced, copy actions show a lightning confirmation, expired notices are fully cleared without leaving an app icon, notification history is removed from expanded mode, and rules can be exported/imported as JSON or tested on demand
- 🧩 **Plugin improvements**: manifest validation and permission prompts, local zip and https URL import, a Hello World example, plugin template, development guide and security notes; plugins now have a dedicated entry in Settings
- 🎵 **Media and lyrics**: relative seeking, volume, shuffle and repeat-mode switching; lyrics requests are cached locally and source switching is more stable; the progress bar no longer overlaps the artwork or text
- 🔐 **Supply chain and release**: workflow dependencies are pinned to full SHAs, CodeQL and Dependabot were added, releases publish a CycloneDX SBOM and cover it in SHA256SUMS, a performance-budget gate and cold-start benchmark run on every release, and Windows signing plus macOS notarization are supported
- 🧹 **Simplified feature set**: removed meeting detection and auto Do Not Disturb, screenshot/recording reminders, to-dos, Pomodoro timers, schedule and holiday countdowns, clipboard history, verification-code detection and large-text copy progress
- 📚 **Docs and community**: added security policy, contributing guide, code of conduct, performance budget, supply-chain verification, release and rollback docs, and a plugin issue template
- ✅ **Verification**: all 828 Windows tests pass, macOS core tests pass, and the release cold-start benchmark is about 3.6 s with a 314 MiB working set and 141 MiB private memory, all within budget

### 校验

发布资产附带 `SHA256SUMS.txt`，可用 `sha256sum -c SHA256SUMS.txt`（macOS/Linux）或 `Get-FileHash`（Windows）核对下载文件完整性。

### Checksums

Every release asset ships with `SHA256SUMS.txt`; verify downloads with `sha256sum -c SHA256SUMS.txt` (macOS/Linux) or `Get-FileHash` (Windows).

## WinIslands 3.1.8（正式版 / Stable）
### 更新内容

- 🔐 **插件安全体系**：插件入口文件必须通过 SHA-256 校验后才会运行；新增「校验并信任」流程、权限白名单与工作目录逃逸防护，导入前会明确展示插件申请的权限；插件进程纳入系统作业对象沙箱，主程序退出时自动结束，单个插件内存上限 1 GB，未声明 processes 权限时禁止派生子进程
- ♿ **可访问性**：自动为按钮、输入框、滑块等控件补齐屏幕阅读器名称和帮助文本；新通知与复制成功提示可通过 UI Automation 播报；高对比度模式下关闭半透明光学层并改用系统颜色，内容始终保持清晰可读
- 🔄 **更新流程加固**：下载完成后对落盘文件再次校验 SHA-256 与文件大小，校验失败立即删除临时文件；设置页可直接查看下载进度与校验结果，并一键重启完成安装
- 🧪 **稳定性验证**：新增连续展开/收起 2000 次压力测试、动画令牌失效测试与更新包校验测试，旧的动画回调不会再改写最终状态
- ⚙️ **构建与发布**：升级到 .NET 10；新增 Windows x64 / ARM64 与 macOS Intel / Apple Silicon 自动化构建流水线，包含安装包、签名脚本与发布资产 SHA256 清单
- 📚 **文档整理**：更新日志按版本归档，新增常见问题、故障排查与插件安全指南，旧链接自动指向新的归档位置
- ✅ **质量验证**：Release 编译 0 错误，全部 701 项单元测试通过；Windows x64 / ARM64 便携版与安装包已完成校验

## WinIslands 3.1.8 (Stable)
### What's New

- 🔐 **Plugin security**: plugin entry files now run only after SHA-256 verification. Added a verify-and-trust flow, a permission allow-list, and working-directory escape protection; requested permissions are shown before import. Plugin processes run inside a system job object that ends with the app, caps each plugin at 1 GB of memory, and blocks child processes unless the plugin declares the processes permission
- ♿ **Accessibility**: buttons, text boxes and sliders automatically receive screen-reader names and help text; new notices and copy confirmations can be announced through UI Automation; high-contrast mode disables translucent optical layers and switches to system colors for readability
- 🔄 **Hardened updates**: the downloaded file is re-verified against its SHA-256 hash and size, and the temporary file is deleted on mismatch. Settings now shows download progress and verification status with a one-click restart to install
- 🧪 **Stability**: added a 2000-iteration expand/collapse stress test, animation-token invalidation tests and update-package verification tests, so stale animation callbacks can no longer overwrite the final state
- ⚙️ **Build and release**: upgraded to .NET 10; added automated pipelines for Windows x64 / ARM64 and macOS Intel / Apple Silicon, including an installer, signing scripts and a SHA256 manifest for release assets
- 📚 **Documentation**: release notes are archived per version, with new FAQ, troubleshooting and plugin-security guides; old links now point to the archive
- ✅ **Verification**: Release build with 0 errors and all 701 unit tests passing; Windows x64 / ARM64 portable builds and the installer were verified

### 校验

发布资产附带 `SHA256SUMS.txt`，可用 `sha256sum -c SHA256SUMS.txt`（macOS/Linux）或 `Get-FileHash`（Windows）核对下载文件完整性。

### Checksums

Every release asset ships with `SHA256SUMS.txt`; verify downloads with `sha256sum -c SHA256SUMS.txt` (macOS/Linux) or `Get-FileHash` (Windows).

## WinIslands 3.1.7（正式版 / Stable）
### 更新内容

- 🧊 **界面质感重新设计**：设置、右键菜单、托盘菜单、首次引导与媒体源检查页统一为真实桌面采样的高斯毛玻璃；灵动岛与展开态保持经典纯黑，不引入液态玻璃
- 🖼️ **毛玻璃背景修复**：新增 Windows 11 主题壁纸回退读取（TranscodedWallpaper 与缓存缩略图），注册表壁纸路径为空或系统接口拒绝访问时，仍能显示真实模糊背景
- 🚪 **首次启动引导**：新增三步引导，依次确认媒体来源、在线歌词与通知权限，并可直接检查当前播放器连接；老用户升级不会重复弹出
- 🔎 **设置页增强**：新增设置搜索、恢复默认设置、创建示例插件与插件依赖提示，查找和调试更直接
- 🔔 **通知合并与免打扰**：同一应用的连续通知合并显示并标注 ×N 次数；开启免打扰后不再弹出通知，也不会残留圆形应用图标
- 🧭 **展开/收起稳定性**：新增展开动画状态机，旧动画的延迟回调会被丢弃，连续展开、收起不再出现方形直角、尺寸错位或画面闪回
- ⚡ **后台活动节流**：锁屏、全屏、省电模式或隐藏灵动岛时自动暂停或降频后台轮询，降低常驻资源占用
- 🎵 **歌词与媒体页细节**：歌词翻译/复制按钮改为紧凑样式；展开音乐页进度条独立占行，时间文字与封面、歌名、控制按钮不再重叠
- 🛠️ **代码结构整理**：窗口与视图模型按媒体、歌词、动画、通知等职责拆分，便于后续维护；新增引导、后台节流、展开状态机等单元测试
- ✅ **质量验证**：Release 编译 0 错误，682 项单元测试全部通过；Windows x64 / ARM64 便携版与通用安装包、macOS Intel / Apple Silicon 版本均已构建

## WinIslands 3.1.7 (Stable)
### What's New

- 🧊 **Refined interface material**: settings, context menu, tray menu, first-run onboarding and the media-source check now share true desktop-sampled Gaussian frosted glass. The island and expanded layout remain classic solid black with no liquid-glass effect
- 🖼️ **Frosted-glass background fix**: added a Windows 11 wallpaper fallback (TranscodedWallpaper and cached thumbnails), so a real blurred backdrop still appears when the registry wallpaper path is empty or the system API denies access
- 🚪 **First-run onboarding**: a three-step guide confirms media sources, online lyrics and notification access, and can check the current player connection. Existing users are not prompted again after upgrading
- 🔎 **Settings improvements**: added settings search, restore-defaults, sample-plugin creation and plugin dependency hints
- 🔔 **Notification grouping and Do Not Disturb**: consecutive notifications from the same app merge into one card with an ×N counter; Do Not Disturb suppresses notifications and no longer leaves a circular app icon behind
- 🧭 **Stable expand/collapse**: a new motion state machine discards late callbacks from stale animations, so repeated expand/collapse no longer produces square corners, wrong sizes or visual flashbacks
- ⚡ **Background activity throttling**: background polling pauses or slows down while the session is locked, a full-screen app is active, battery saver is on, or the island is hidden
- 🎵 **Lyrics and media polish**: compact translate/copy buttons for lyrics; the expanded music progress bar has its own row, with time labels no longer overlapping artwork, title or controls
- 🛠️ **Code organization**: windows and view models are split by responsibility (media, lyrics, animation, notifications), with new unit tests for onboarding, background gating and the motion state machine
- ✅ **Verification**: Release build completed with 0 errors and all 682 unit tests passed. Windows x64 / ARM64 portable builds plus the universal installer, and macOS Intel / Apple Silicon builds, were all produced successfully

### SHA256

| File | SHA256 |
| --- | --- |
| WinIslands-3.1.7-win-x64.exe | 6c147f1dce400afb50c158af5b3c64293cac8e21a8ae3fb2676d72323ea0f98e |
| WinIslands-3.1.7-win-arm64.exe | 507845700fb891558efca1be33dbeae19f5cb0ed7993010f7d0639ce4db705d1 |
| WinIslands-Setup-3.1.7.exe | 45f9b3d687eaeee153f0506611b756a7184fd32035e6799461eff1e018fd4b9a |
| WinIslands-3.1.7-osx-x64.zip | 3a17a045dd54b210c6c26a461ad511c75ec30d96c6def0108f146ce2ff9836ff |
| WinIslands-3.1.7-osx-arm64.zip | 8cfa81a87d645e763dee4e869451832d578abac88ada1270181f92ee6c2b66ca |
---

## 历史版本归档

| 系列 | 归档文件 |
| --- | --- |
| 1.0.x | [docs/release-notes/1.0.md](docs/release-notes/1.0.md) |
| 1.1.x | [docs/release-notes/1.1.md](docs/release-notes/1.1.md) |
| 1.2.x | [docs/release-notes/1.2.md](docs/release-notes/1.2.md) |
| 1.3.x | [docs/release-notes/1.3.md](docs/release-notes/1.3.md) |
| 1.4.x | [docs/release-notes/1.4.md](docs/release-notes/1.4.md) |
| 1.5.x | [docs/release-notes/1.5.md](docs/release-notes/1.5.md) |
| 1.6.x | [docs/release-notes/1.6.md](docs/release-notes/1.6.md) |
| 1.7.x | [docs/release-notes/1.7.md](docs/release-notes/1.7.md) |
| 1.8.x | [docs/release-notes/1.8.md](docs/release-notes/1.8.md) |
| 1.9.x | [docs/release-notes/1.9.md](docs/release-notes/1.9.md) |
| 2.0.x | [docs/release-notes/2.0.md](docs/release-notes/2.0.md) |
| 2.1.x | [docs/release-notes/2.1.md](docs/release-notes/2.1.md) |
| 2.2.x | [docs/release-notes/2.2.md](docs/release-notes/2.2.md) |
| 2.3.x | [docs/release-notes/2.3.md](docs/release-notes/2.3.md) |
| 2.4.x | [docs/release-notes/2.4.md](docs/release-notes/2.4.md) |
| 2.5.x | [docs/release-notes/2.5.md](docs/release-notes/2.5.md) |
| 2.6.x | [docs/release-notes/2.6.md](docs/release-notes/2.6.md) |
| 2.7.x | [docs/release-notes/2.7.md](docs/release-notes/2.7.md) |
| 2.8.x | [docs/release-notes/2.8.md](docs/release-notes/2.8.md) |
| 2.9.x | [docs/release-notes/2.9.md](docs/release-notes/2.9.md) |
| 3.1.x | [docs/release-notes/3.1.md](docs/release-notes/3.1.md) |
