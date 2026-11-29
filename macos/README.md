# WinIslands for macOS

这是 WinIslands 的 Avalonia macOS 版本源码，与 Windows 版本共享媒体、歌词与上岛推送的核心逻辑。

## 目录

```text
macos/
├─ src/WinIslands.Core/     # 平台无关核心：媒体、歌词、插件、通知、设置
├─ src/WinIslands.Mac/      # Avalonia 桌面外壳与灵动岛视图
├─ tests/                   # 核心单元测试
├─ tools/package_mac.py     # 组装 WinIslands.app、签名、公证与 zip / DMG
└─ tools/macho_sign.py      # 交叉构建时的 Mach-O ad-hoc 签名助手
```

## 系统要求与构建目标

项目同时构建两个目标：

| 发布通道 | 目标框架 | UI 框架 | 最低系统 |
| --- | --- | --- | --- |
| 现代版 | `net10.0` | Avalonia 12 | macOS 12.0 |
| macOS 11 兼容版 | `net7.0` | Avalonia 11 | macOS 11.0（Big Sur） |

两个通道都提供 Intel（`osx-x64`）与 Apple 芯片（`osx-arm64`）自包含包，用户无需安装 .NET 运行时。

## 本地构建

需要 .NET 10 SDK；构建 `net7.0` 目标时 SDK 会还原对应的 .NET 7 引用包。

```bash
# 现代版（macOS 12+）
dotnet publish src/WinIslands.Mac/WinIslands.Mac.csproj -c Release -f net10.0 -r osx-arm64 --self-contained true -o build/publish/osx-arm64
dotnet publish src/WinIslands.Mac/WinIslands.Mac.csproj -c Release -f net10.0 -r osx-x64   --self-contained true -o build/publish/osx-x64

# macOS 11 兼容版（Big Sur）
dotnet publish src/WinIslands.Mac/WinIslands.Mac.csproj -c Release -f net7.0 -r osx-arm64 --self-contained true -o build/publish-macos11/osx-arm64
dotnet publish src/WinIslands.Mac/WinIslands.Mac.csproj -c Release -f net7.0 -r osx-x64   --self-contained true -o build/publish-macos11/osx-x64

# 分别打包
python3 tools/package_mac.py --flavor modern
python3 tools/package_mac.py --flavor legacy
```

产物位于 `dist/<版本>/`：

- 现代版：`WinIslands-<版本>-osx-arm64.zip` / `WinIslands-<版本>-osx-x64.zip`
- 兼容版：`WinIslands-<版本>-macos11-arm64.zip` / `WinIslands-<版本>-macos11-x64.zip`
- 在 macOS 上还会为两种通道生成对应 DMG。

`build/` 与 `dist/` 都是构建产物，不进入 Git，也不写入仓库根 `releases/`。

## 正式签名与公证

未签名的构建只做 ad-hoc 签名，首次打开需要右键「打开」。正式发行需要 Apple Developer ID 以及公证凭据：

- `MACOS_SIGN_IDENTITY`：例如 `Developer ID Application: Your Name (TEAMID)`
- `MACOS_CERTIFICATE_BASE64`、`MACOS_CERTIFICATE_PASSWORD`：Developer ID Application 证书（.p12）的 Base64 与密码，工作流会导入临时钥匙串
- `APPLE_ID`、`APPLE_TEAM_ID`、`APPLE_APP_PASSWORD`：用于 `notarytool`

GitHub Actions 的 `release.yml` 分别以 `--require-signing --flavor modern` 和 `--require-signing --flavor legacy` 调用打包脚本。缺少任一凭据、签名失败、公证不是 `Accepted`、staple 或 Gatekeeper 校验失败都会让发布工作流失败，不会产出未公证的正式资产。

本地开发可以不传 `--require-signing`，此时生成 ad-hoc 签名的 zip，仅供本机测试，不得上传到 Release。

## 发布前检查

- 验证现代包 `LSMinimumSystemVersion` 为 `12.0`，兼容包为 `11.0`。
- 扫描兼容包内全部 Mach-O，确认没有组件的最低系统版本高于 `11.0`。
- 在实际 macOS 上验证媒体控制、歌词、多显示器与通知行为；macOS 11 兼容包至少在一台 Big Sur 设备上完成启动与基础交互检查。
- 核对 zip / DMG 的 SHA256、Apple 公证状态与应用启动。
- 不要在仓库或 Release 资产中放入证书、密码或个人配置。
