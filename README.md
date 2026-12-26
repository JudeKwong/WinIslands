<div align="center">

<img src="docs/winislands-logo.png" width="104" alt="WinIslands" />

# WinIslands · Windows 灵动岛

**一抬眼，桌面信息都在岛上。**

把媒体、歌词、通知、系统状态和第三方信息，收进一颗会呼吸的胶囊。

[![最新版本](https://img.shields.io/github/v/release/JudeKwong/WinIslands?color=6C5CE7&label=最新版本)](https://github.com/JudeKwong/WinIslands/releases/latest)
[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4)](#下载安装)
[![开源许可](https://img.shields.io/badge/License-MIT-3cbf91)](LICENSE)
[![.NET 与 WPF](https://img.shields.io/badge/.NET%2010-WPF-8b6ca8)](#从源码构建)

**[下载 Windows 版](https://github.com/JudeKwong/WinIslands/releases/latest)** · [快速上手](#快速上手) · [插件开发](docs/PLUGIN_DEVELOPMENT.md) · [上岛 API](docs/IslandAPI.md) · [更新记录](CHANGELOG.md) · [常见问题](docs/FAQ.md) · [反馈问题](https://github.com/JudeKwong/WinIslands/issues)

</div>

WinIslands 是一款开源的 Windows 灵动岛组件。平时收起在屏幕顶部，鼠标靠近就展开；切歌、看歌词、处理通知、查看系统状态，都能在抬手之间完成。

它使用 **.NET 10 + WPF** 原生构建，不依赖 Electron，支持 Windows 10 / 11 与 x64 / ARM64。界面、组件和交互都可以按自己的习惯调整。

![WinIslands 品牌主视觉：Windows 上的灵动岛](docs/images/readme/hero.webp)

## 听歌时，歌词就在抬眼处

播放、暂停、切歌、调节音量和拖动进度，都能直接在岛上操作。展开时看完整歌词，收起后只留一行，让桌面继续做自己的事。

![音乐播放控制、展开歌词与逐字高亮](docs/images/readme/music.webp)

- **主流播放器兼容**：通过 Windows 全局媒体会话（SMTC）接入网易云音乐、QQ 音乐、Spotify、Apple Music 等播放器，并额外支持 Cider 本地 API。
- **逐字歌词与双语显示**：本地 LRC、AMLL TTML、播放器歌词接口和可选在线歌词统一管理，支持逐字高亮、翻译、一句复制和逐首时间微调。
- **歌词源随手切换**：在自动、本地 LRC、AMLL TTML、Cider API 和在线歌词之间循环切换，立即重新加载当前歌曲。
- **独立歌词窗口**：需要把歌词放到别处时，可以单独打开歌词小窗。

## 消息来了，看一眼岛边

普通通知、微信和 QQ 提醒会以统一的胶囊样式出现。红点、应用图标、标题和摘要重新对齐，紧凑态与展开态使用同一套交互。

- **通知卡片重新设计**：统一为双行胶囊布局，长文本自动省略，图片、进度、按钮和输入框等富内容按需展开。
- **操作按钮统一在下方**：「查看」和「关闭」使用一致的尺寸、悬停底色和按压缩放反馈。
- **微信 / QQ 快速跳转**：点「查看」切回对应窗口，关闭后继续展示队列中的下一条。
- **通知动效**：普通通知带矢量铃铛衰减摆动，复制完成等操作提供轻量反馈。

## 把常用信息摆在手边

时间、天气、日期、CPU / GPU / 内存 / 磁盘、网络速度、电量、输入法和快捷开关等 30+ 组件，都可以自由组合。

![紧凑态与展开态：组件、歌词和媒体控制](docs/images/readme/components.webp)

| 想看的 | WinIslands 能做什么 |
| --- | --- |
| 今天的时间和天气 | 时间、日期、农历、节气与天气组件，单行或多行排列 |
| 电脑现在怎么样 | CPU、GPU、内存、磁盘、网络、电量和音频波纹状态 |
| 常用操作快一点 | 快捷开关、媒体控制与系统状态 |
| 只看自己需要的 | 组件显隐、图标、排序、播放 / 空闲状态分别配置 |

组件支持拖拽排序、单行 / 多行模式、自定义图标和字体缩放。完整布局可以在 **设置 → 组件** 中调整。

## 插件，把岛变成自己的

WinIslands 支持本地组件插件。插件以独立进程运行，读取标准输出后更新组件，不会加载进主进程；插件崩溃、超时或返回错误 JSON 也不会拖垮应用。

- 支持 `.exe`、`.cmd`、`.bat`、`.ps1` 和 `.com` 入口。
- 可设置启动运行、定时刷新、超时和最大输出大小。
- 用户插件目录与便携插件目录同时扫描，同名插件以用户目录优先。
- **设置 → 插件** 可以查看已加载插件、打开插件目录、重新扫描，并直接打开开发指南。

插件结构与输出协议见 [插件开发指南](docs/PLUGIN_DEVELOPMENT.md)。

## 任何应用，都能把信息送上岛

通过本地 HTTP / WebSocket 接口，第三方软件可以把下载进度、任务状态、播放通知或其他实时信息推送到灵动岛。

![本地 API 推送卡片与灵动岛实时展示](docs/images/readme/api.webp)

| 方法 | 路径 | 用途 |
| --- | --- | --- |
| `POST` | `/v1/island/push` | 推送或更新一张卡片 |
| `POST` | `/v3/island/push` | 支持图片、动态进度和心跳续期 |
| `PATCH` | `/v3/island/push/{id}` | 部分更新卡片 |
| `DELETE` | `/v1/island/push/{id}` | 移除卡片 |
| `GET` | `/v1/island/active` | 查询当前活跃卡片 |
| `GET` | `/v3/ws` | WebSocket 双向通道 |
| `GET` | `/v1/health` | 健康检查 |

支持标题、正文、图标、副标题、进度、按钮、输入框、图片、主题、强调色和优先级队列。推送不会改变灵动岛宽度。

完整接口与示例见 [上岛 API 文档](docs/IslandAPI.md)、[上岛 API 开发文档](docs/IslandAPI-Development.md) 和 [SDK 示例](docs/sdk-examples)。

## 展开是面板，收起是状态

- **悬停展开**：鼠标靠近自动展开，移开后收回，无需额外点击。
- **滚轮切换页面**：展开模式下用鼠标滚轮横向切换，动画保持连续。
- **尺寸统一**：展开状态使用固定尺寸，避免不同页面之间跳动或显示不全。
- **控制区固定在下方**：播放、切歌、音量和页面切换放在统一位置。
- **多主题与高 DPI**：内置多套主题、自定义强调色和壁纸取色，适配 PerMonitorV2 高 DPI。
- **贴近桌面习惯**：支持边缘吸附、全屏 / 锁屏自动隐藏、开机自启、勿扰模式和全局快捷键。

## 底部 Dock 与顶部菜单栏

除了顶部的灵动岛，WinIslands 还可以带上一套 macOS 风格的桌面外壳：底部一条会随鼠标扫过依次抬起的程序坞，顶部一条常驻菜单栏。

- **默认关闭**：Dock 与顶部菜单栏默认不启用，可在「设置 → Dock 设置 / 菜单栏设置」中分别开启；旧配置升级时会一次性关闭。
- **Dock**：固定应用 + 最近使用（最多 3 个）+ 运行中的应用，另有应用、下载与回收站入口；鼠标扫过时按波峰放大并在图标上方显示应用名称气泡，点击启动 / 切到前台 / 再次点击最小化；Shift+点击或中键开新窗口，Alt+点击最小化全部窗口；拖拽可重排、拖出取消固定；图标可显示未读徽标与运行提示点，启动时会弹跳。
- **右键窗口列表**：右键图标列出该应用的窗口（点击恢复）、新建窗口、关闭当前窗口、显示 / 最小化全部窗口、固定或移除、退出应用；板面右键可切换自动隐藏、最近应用、应用入口、下载、回收站、徽标与隐藏任务栏。
- **应用库**：「应用」图标打开应用库窗口，可搜索开始菜单里的应用，双击启动或一键固定到 Dock。
- **显示与工作区**：开启后 Dock 默认常驻显示（可在 Dock 设置里开启自动隐藏：鼠标碰到底边才滑出，移开后收回）；默认开启「保证应用窗口不被 Dock 覆盖」，只预留 Dock 胶囊实际占用的一条高度，应用窗口最大化的下沿正好停在 Dock 上方，其余底部空间全部释放。取消该选项（或开启自动隐藏）后不预留空间，窗口可以延伸到 Dock 后面。全屏应用或演示模式下自动隐藏；也可选择在 Dock 运行时隐藏 Windows 任务栏（退出或关闭时恢复）。
- **菜单栏**：左侧显示 WinIslands 菜单（设置、Dock、菜单栏、插件、灵动岛开关、锁定 / 睡眠 / 重启 / 关机等系统操作）和当前应用名；中间为当前应用镜像原生菜单（无原生菜单的应用提供文件 / 编辑 / 查看 / 窗口 / 帮助通用菜单）；右侧的电量、网络、后台应用、搜索、控制中心、日期 / 时钟都可以点击打开面板。菜单打开时鼠标移到另一个菜单或状态项会自动切换过去。
- **为灵动岛让位**：菜单栏中央的缺口是实时的——随灵动岛展开变宽、收起变窄、隐藏后自动合拢，并按岛体当前的圆角紧密贴合；底板和玻璃在缺口处断开，灵动岛本身仍贴在屏幕顶端。
- **透明与玻璃**：顶部菜单栏默认全透明（没有底板、描边和玻璃，只有文字与图标，空白处点击穿透）；取消「菜单栏设置」里的「全透明」后恢复半透明 / 纯色底板与液态玻璃。Dock 使用真实的液态玻璃图层；下拉菜单与右键菜单保持圆角 + 液态玻璃，跟随明暗主题。
- **同步任务栏**：Dock 设置里可以「同步 Windows 任务栏固定顺序」，只读取真正固定到 Windows 任务栏的应用（不含仅因运行而显示在任务栏上的窗口），按任务栏顺序排列 Dock 固定项。
- **四组设置**：左侧导航分成「灵动岛设置」「Dock 设置」「菜单栏设置」「插件」四组；原有设置全部归入灵动岛组，插件独立成第四组。

## 下载安装

**[前往 GitHub Releases 下载最新版](https://github.com/JudeKwong/WinIslands/releases/latest)**

| 下载文件 | 平台 / 使用方式 |
| --- | --- |
| `WinIslands-版本号-for-Windows.exe` | Windows 10 2004+ / Windows 11 通用安装包，自动选择 x64 或 ARM64，可选择桌面快捷方式和开机自启 |
| `WinIslands-版本号-for-MacOS-Apple-Silicon.dmg` | macOS 11 Big Sur 及以上，适用于 M1 / M2 / M3 / M4 等 Apple 芯片 Mac |
| `WinIslands-版本号-for-MacOS-Intel.dmg` | macOS 11 Big Sur 及以上，适用于 Intel 芯片 Mac |

**系统要求**：Windows 10 2004+ / Windows 11，或 macOS 11 Big Sur 及以上。发布包均为自包含版本，无需另外安装 .NET 运行时。

### macOS

macOS 版与 Windows 版共用同一套灵动岛交互和媒体/歌词能力，同样从 [GitHub Releases](https://github.com/JudeKwong/WinIslands/releases/latest) 下载：

macOS 安装包按芯片拆分为 `WinIslands-版本号-for-MacOS-Apple-Silicon.dmg` 与 `WinIslands-版本号-for-MacOS-Intel.dmg`。请按 Mac 芯片下载对应 DMG，每个包只包含一个 App；两者都使用 .NET 7 + Avalonia 11 构建，最低要求 macOS 11 Big Sur。

**系统要求**：macOS 11 (Big Sur) 及以上，Apple Silicon 与 Intel Mac 均支持。macOS 版使用系统媒体控制（Music.app / Spotify / Cider）与 `osascript` 通知，不需要额外安装运行时。

**升级与卸载**：直接从新版本安装包覆盖安装即可保留设置和数据；卸载默认保留 `%APPDATA%\WinIslands` 中的个人配置。

Release 页面提供上面三个安装包，并为两个 macOS 安装包附带 .sha256 校验文件；需要确认来源时可执行 `gh attestation verify WinIslands-3.2.4-for-Windows.exe --repo JudeKwong/WinIslands`。

<details>
<summary id="快速上手"><b>快速上手</b></summary>

1. 下载并运行安装包或便携版，托盘出现 WinIslands 图标。
2. 播放任意音乐，灵动岛会通过系统媒体会话显示播放信息。
3. 鼠标移到岛上展开面板，移开后自动收回。
4. 打开 **设置**，选择主题、组件、插件、通知和开机自启。
5. 关闭主窗口只会隐藏到托盘；需要完全退出时使用托盘菜单中的「退出」。

常用快捷键：

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+Alt+P` | 播放 / 暂停 |
| `Ctrl+Alt+←` / `Ctrl+Alt+→` | 上一首 / 下一首 |
| `Ctrl+Alt+I` | 显示 / 隐藏灵动岛 |
| `Ctrl+Alt+Space` | 展开 / 收起 |

常用命令行参数：`--demo` 演示模式 · `--diagnose` 输出诊断报告 · `--settings` 启动时打开设置。

</details>

<details>
<summary><b>插件开发</b></summary>

插件放在以下任一目录：

```text
%APPDATA%\WinIslands\plugins\<plugin-id>\plugin.json
<WinIslands.exe 所在目录>\plugins\<plugin-id>\plugin.json
```

最小结构：

```text
hello-world/
├─ plugin.json
└─ run.ps1
```

插件向标准输出返回 UTF-8 JSON，例如：

```json
{
  "components": [
    {
      "id": "hello",
      "text": "本地组件 · 08:53:10",
      "icon": "🧩",
      "tooltip": "这是一个由本地插件贡献的 WinIslands 组件。",
      "show_when_playing": true,
      "show_when_idle": true,
      "order": 50
    }
  ]
}
```

字段、刷新策略、示例脚本和错误处理见 [插件开发指南](docs/PLUGIN_DEVELOPMENT.md)。

</details>

<details>
<summary><b>上岛 API 示例</b></summary>

默认基址为 `http://127.0.0.1:9840`，端口可在设置中修改。

```powershell
$body = @{
    id = "download-1"
    title = "正在下载"
    body = "WinIslands-3.2.4-for-Windows.exe"
    progress = 0.65
    type = "info"
} | ConvertTo-Json

Invoke-RestMethod -Method Post `
    -Uri "http://127.0.0.1:9840/v1/island/push" `
    -ContentType "application/json" `
    -Body $body
```

按钮、图片、动态进度、心跳续期、WebSocket 和输入框用法见 [上岛 API 文档](docs/IslandAPI.md)。

</details>

<details>
<summary><b>配置、数据与隐私</b></summary>

- 配置文件位于 `%APPDATA%\WinIslands\settings.json`，设置界面的改动会即时生效。
- 插件位于 `%APPDATA%\WinIslands\plugins`。
- 无遥测、无广告、无数据上报。除用户主动开启的在线歌词和天气外，应用保持离线。
- 唯一联网场景包括 Cider 封面、AMLL 逐字歌词、在线歌词和天气查询。
- 所有配置、日志与用户数据只保存在本机。

</details>

<details>
<summary id="从源码构建"><b>从源码构建与参与开发</b></summary>

需要 Windows 10 2004+ / Windows 11 和 .NET 10 SDK。

macOS 部分需要 macOS 11+、.NET 10 SDK 与 Xcode Command Line Tools。正式发布固定构建 net7.0 + Avalonia 11，最低系统版本为 macOS 11.0：

```bash
cd macos
AVALONIA_TELEMETRY_OPTOUT=1 dotnet build src/WinIslands.Mac/WinIslands.Mac.csproj -c Release -f net7.0
dotnet test tests/WinIslands.Core.Tests/WinIslands.Core.Tests.csproj -c Release
python3 tools/package_mac.py --version <版本号>
```

```powershell
dotnet build src\WinIslands\WinIslands.csproj -c Release
dotnet test tests\WinIslands.Tests\WinIslands.Tests.csproj -c Release
```

发布自包含版本：

```powershell
.\build\publish.ps1
```

框架依赖版本：

```powershell
.\build\publish.ps1 -FrameworkDependent
```

生成安装包需要 [Inno Setup 6](https://jrsoftware.org/isinfo.php)：

```powershell
iscc.exe build\release-<版本>.iss
```

关键目录：

```text
src\WinIslands\             应用主体
macos\src\WinIslands.Mac\   macOS 版（正式发布使用 net7.0，最低 macOS 11）
macos\src\WinIslands.Core\  macOS 共享的核心逻辑
tests\WinIslands.Tests\     测试
docs\IslandAPI.md           上岛 API 文档
docs\PLUGIN_DEVELOPMENT.md  插件开发指南
docs\FAQ.md                 常见问题
docs\TROUBLESHOOTING.md     故障排查
docs\PLUGIN_SECURITY.md     插件安全模型
docs\PERFORMANCE_BUDGET.md  性能预算与发布门禁
docs\SUPPLY_CHAIN.md        供应链与构建验证
docs\RELEASING.md           发布、资产命名与回滚
docs\release-notes\         历史版本更新日志
build\                      发布与安装脚本
```

</details>

## 参与贡献

欢迎提交缺陷修复、插件、文档与界面建议。

- 开发环境、构建命令与 PR 要求见 [贡献指南](CONTRIBUTING.md)。
- 安全问题请按 [安全政策](SECURITY.md) 私密报告，不要开公开 Issue。
- 依赖锁定、CodeQL 与构建来源证明说明见 [供应链与构建验证](docs/SUPPLY_CHAIN.md)。
- 维护者发布流程见 [发布与回滚](docs/RELEASING.md)。

## 开源与致谢

WinIslands 原创代码采用 [MIT License](LICENSE)。.NET、WPF、Windows SDK 以及开发测试依赖的许可说明见 [THIRD_PARTY.md](THIRD_PARTY.md)。

感谢所有使用、反馈和参与改进 WinIslands 的朋友。

## 感谢支持

![WinIslands 分享卡片：免费、开源、无遥测](docs/images/readme/share.webp)

如果 WinIslands 让你的桌面顺手了一点，欢迎点一个 **Star**，也欢迎通过 [Issues](https://github.com/JudeKwong/WinIslands/issues) 反馈问题和建议。

<div align="center">

**[下载 WinIslands](https://github.com/JudeKwong/WinIslands/releases/latest)** · [官网](https://WinIslands.JudeKwong.com) · [更新记录](CHANGELOG.md) · [贡献指南](CONTRIBUTING.md)

</div>
