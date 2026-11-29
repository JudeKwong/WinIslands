# AGENTS.md — WinIslands 项目约定

## 硬性平台要求

- **所有 macOS 功能必须兼容 macOS 11 (Big Sur) 及以上**，这是长期规则，不是一次性任务。
- macOS 双通道构建，任何功能都必须两边同时通过：
  - 现代通道：`net10.0` + Avalonia 12（macOS 12+）
  - 兼容通道：`net7.0` + Avalonia 11.0.13（macOS 11+，`LSMinimumSystemVersion` = 11.0）
- 禁止在兼容通道使用 macOS 12+ 才有的系统 API（UserNotifications、SwiftUI 新 API、`NSWindow` 新方法等）；
  需要系统能力时优先走 `/usr/bin/osascript`、AppleScript 或纯托管实现。
- 新增/修改代码后必须至少验证：
  ```powershell
  $env:AVALONIA_TELEMETRY_OPTOUT='1'
  dotnet build macos/src/WinIslands.Mac/WinIslands.Mac.csproj -c Debug -f net7.0
  dotnet build macos/src/WinIslands.Mac/WinIslands.Mac.csproj -c Debug -f net10.0
  dotnet test  macos/tests/WinIslands.Core.Tests/WinIslands.Core.Tests.csproj -c Debug
  ```
- 兼容性回归由 `macos/tests/WinIslands.Core.Tests/MacOS11CompatibilityTests.cs` 兜底，新增 macOS 能力时同步补用例。

## 仓库与构建

- Git 仓库根目录是 `WinIsland-main/`，外层 `WinIsland/` 不是仓库，不要在外层执行 Git 命令。
- 工作区可能有大量未提交改动：**禁止 `git reset` / `git checkout --` / 删除未确认文件**。
- 构建必须设置 `AVALONIA_TELEMETRY_OPTOUT=1`，否则 Avalonia 会尝试写日志导致沙箱失败。
- Windows 测试里的 `IslandApiServer` 用 HttpListener（HTTP.sys），**需要管理员权限**才能注册监听前缀；
  非管理员下 `IslandLanAuthTests` 的 3 个用例会因端口注册失败而报错，这不是产品缺陷。

## 文件管理（遵循《通用文件管理要求》）

- 产物按版本放 `releases/<版本号>/`，源码与产物分离，根目录只留源码/文档/配置。
- 本地只保留最小产物，正式版才上传远端完整资产；临时文件用后即删。
- **不得结束用户正在运行的程序**；文件被占用时改名或提示用户，不强制删除。
- 删除/移动目录前必须确认目标路径与版本号。

## 宣传片

- 宣传片最终文件：`promo/winislands-90s/renders/final/winislands-90s-readme-final.mp4`（1:30 / 60FPS），**不得删除**。
