# 供应链与构建验证

本文件说明 WinIslands 如何降低依赖被篡改、构建不可追溯与发布资产被替换的风险。

## 依赖与工作流锁定

- 所有 GitHub Actions 的 `uses:` 都固定到完整提交 SHA，并在行尾保留版本注释，避免标签被移动导致执行未知代码。
- NuGet 依赖通过 `PackageReference` 管理，CI 使用锁定的 SDK 版本还原。
- 发布构建使用 .NET 10 SDK，Windows 与 macOS 分别在对应 runner 上构建。

## 自动依赖更新

[.github/dependabot.yml](../.github/dependabot.yml) 每周检查：

- 根目录 NuGet 依赖；
- `macos` 目录 NuGet 依赖；
- GitHub Actions；
- `build` 目录 Python 依赖。

同类依赖按组提交，默认忽略主版本升级，减少破坏性变更直接进入主分支。

## 静态分析

[.github/workflows/codeql.yml](../.github/workflows/codeql.yml) 在推送、PR 与每周计划任务中运行 CodeQL：

- C#：手动构建 Windows 解决方案后分析；
- JavaScript / TypeScript：对官网与脚本做无构建分析。

结果上传到 GitHub Security 面板，并遵循仓库的告警处理流程。

## SBOM

每个正式版本都会生成 CycloneDX 1.5 软件物料清单：

```text
WinIslands-<version>-sbom.cdx.json
```

生成脚本为 [build/generate_sbom.py](../build/generate_sbom.py)，内容包含：

- 发布资产（exe / zip / dmg）的名称、大小与 SHA-256；
- 从 `nuget-windows.json` 与 `nuget-macos.json` 提取的 NuGet 组件及版本；
- 生成时间与工具信息。

发布工作流会先用 `json.tool` 校验 SBOM 可解析，再上传为 Release 资产。

本地生成示例：

```powershell
python build/generate_sbom.py --artifacts artifacts --version 3.2.0 --output artifacts/WinIslands-3.2.0-sbom.cdx.json
```

## 构建来源证明

发布工作流使用 GitHub 官方 `actions/attest-build-provenance` 为 Windows 便携版、安装包以及 macOS 的 zip / dmg 生成构建来源证明（SLSA build provenance）。证明由 GitHub OIDC 签发，记录构建仓库、提交、工作流与产物摘要，可用以下命令验证：

```bash
gh attestation verify WinIslands-3.2.0-win-x64.exe --repo JudeKwong/WinIslands
```

来源证明与 SHA256 校验和互为补充：校验和防篡改，来源证明说明产物确实由本仓库的发布工作流构建。

## 校验和

Release 会生成 `SHA256SUMS.txt`，覆盖：

- `WinIslands-<version>-win-x64.exe`
- `WinIslands-<version>-win-arm64.exe`
- `WinIslands-Setup-<version>.exe`
- `WinIslands-<version>-osx-x64.zip` / `.dmg`
- `WinIslands-<version>-osx-arm64.zip` / `.dmg`
- `WinIslands-<version>-macos11-x64.zip` / `.dmg`
- `WinIslands-<version>-macos11-arm64.zip` / `.dmg`
- `WinIslands-<version>-sbom.cdx.json`
- `WinIslands-<version>-signatures.json`（Windows 签名报告）
- `WinIslands-<version>-macos-signatures.json`（现代 macOS 包签名与公证报告）
- `WinIslands-<version>-macos11-signatures.json`（macOS 11 兼容包签名与公证报告）

下载后校验：

```powershell
# Windows
Get-FileHash .\WinIslands-3.2.0-win-x64.exe -Algorithm SHA256
```

```bash
# macOS
shasum -a 256 WinIslands-3.2.0-osx-arm64.dmg
```

将结果与 `SHA256SUMS.txt` 中对应行比较。校验和文件本身也随 Release 发布。

## 签名与公证

发布流程支持 Windows 代码签名与 Apple 公证。配置完整凭据时，`release.yml` 会执行签名、公证和 Gatekeeper 校验；只配置部分凭据时会在构建开始前失败。证书、密码与 Apple 凭据只存放在 GitHub Actions Secrets，不进入仓库、日志或发布资产。

- **Windows**：配置签名凭据后，对 x64 / ARM64 便携版与安装包统一执行 Authenticode 签名，验证证书链、签名状态与 RFC 3161 时间戳，并生成 `WinIslands-<version>-signatures.json` 签名报告。
- **macOS**：配置公证凭据后，打包脚本使用 `--require-signing`，递归签名全部 Mach-O，启用 Hardened Runtime 与 entitlements，要求公证状态为 `Accepted`，对 App 与 DMG 执行 staple / validate 并通过 `spctl` 检查，生成 `WinIslands-<version>-macos-signatures.json` 公证报告。

证书、密码与 Apple 凭据只存放在 GitHub Actions Secrets，不进入仓库、日志或发布资产。

## 漏洞响应

- 依赖漏洞由 Dependabot 与 CodeQL 发现后按严重程度处理；
- 安全问题的私密报告流程见 [SECURITY.md](../SECURITY.md)；
- 修复版本优先通过补丁发布，并在 CHANGELOG 中说明影响范围。
