# WinIslands for macOS

这是 WinIslands 的 Avalonia macOS 版本源码，与 Windows 版本共享媒体、歌词与上岛推送的核心逻辑。

## 目录

```text
macos/
├─ src/WinIslands.Core/     # 平台无关核心：媒体、歌词、插件、通知、设置
├─ src/WinIslands.Mac/      # Avalonia 桌面外壳与灵动岛视图
├─ tests/                   # 核心单元测试
├─ tools/package_mac.py     # 组装 WinIslands.app、签名、公证与 zip / DMG
└─ tools/macho_sign.py      # 交叉构建时的 Mach-O 签名助手
```

## 系统要求与构建目标

正式发布统一使用 `net7.0` + Avalonia 11，最低系统为 macOS 11.0（Big Sur）。发布包按芯片拆分为 Apple Silicon（`osx-arm64`）与 Intel（`osx-x64`）两个自包含 DMG，用户按 Mac 芯片下载，不需要单独安装 .NET 运行时。

## 本地构建

需要 .NET 10 SDK；构建 `net7.0` 目标时 SDK 会还原对应的 .NET 7 引用包。

```bash
dotnet publish src/WinIslands.Mac/WinIslands.Mac.csproj -c Release -f net7.0 -r osx-arm64 --self-contained true -o build/publish-macos11/osx-arm64
dotnet publish src/WinIslands.Mac/WinIslands.Mac.csproj -c Release -f net7.0 -r osx-x64 --self-contained true -o build/publish-macos11/osx-x64

python3 tools/package_mac.py --version <版本号>
```

产物位于 `dist/<版本>/`：

- macOS 上生成 `WinIslands-<版本>-for-MacOS-Apple-Silicon.dmg` 与 `WinIslands-<版本>-for-MacOS-Intel.dmg`，每个 DMG 只包含对应芯片的一个 App。
- 非 macOS 主机生成对应芯片的 ZIP 用于冒烟测试，不用于发布。

`build/` 与 `dist/` 都是构建产物，不进入 Git，也不写入仓库根 `releases/`。

## 正式签名与公证

正式发行需要 Apple Developer ID 以及公证凭据；本地开发构建使用 ad-hoc 签名，首次打开可能需要在「系统设置 → 隐私与安全性」中允许。凭据包括：

- `MACOS_SIGN_IDENTITY`：例如 `Developer ID Application: Your Name (TEAMID)`
- `MACOS_CERTIFICATE_BASE64`、`MACOS_CERTIFICATE_PASSWORD`：Developer ID Application 证书（.p12）的 Base64 与密码，工作流会导入临时钥匙串
- `APPLE_ID`、`APPLE_TEAM_ID`、`APPLE_APP_PASSWORD`：用于 `notarytool`

GitHub Actions 的 `release.yml` 只构建 net7.0 的 Apple Silicon 与 Intel 两个 RID，并调用一次 `package_mac.py` 分别生成两个按芯片拆分的 DMG。配置完整凭据时传入 `--require-signing`；签名失败、公证不是 `Accepted`、staple 或 Gatekeeper 校验失败都会让发布工作流失败。

本地开发不传 `--require-signing` 时，脚本仍会生成用于本机测试的 DMG，但不得上传到 Release。

## 发布前检查

- 验证两个 DMG 内 App 的 `LSMinimumSystemVersion` 均为 `11.0`。
- 分别扫描两个 App 内全部 Mach-O，确认没有组件的最低系统版本高于 `11.0`。
- 在实际 macOS 上验证媒体控制、歌词、多显示器与通知行为；至少在一台 Big Sur 设备上完成启动与基础交互检查。
- 核对两个 DMG 的 SHA256、Apple 公证状态与各自 App 的启动。
- 不要在仓库或 Release 资产中放入证书、密码或个人配置。
