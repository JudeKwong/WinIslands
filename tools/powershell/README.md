# WinIslands PowerShell 模块

把 WinIslands 上岛 API 封装成 PowerShell 原生命令，适合放进脚本、任务计划、CI 步骤。

## 安装

无需安装，直接导入：

```powershell
Import-Module .\tools\powershell\WinIslands\WinIslands.psd1
```

想全局可用，把 `tools\powershell\WinIslands` 复制到 `$env:USERPROFILE\Documents\PowerShell\Modules\`（PowerShell 7）
或 `$env:USERPROFILE\Documents\WindowsPowerShell\Modules\`（Windows PowerShell 5.1）。

macOS 11 (Big Sur) 及以上使用 PowerShell 7（`brew install powershell` 或官方 pkg），全局安装位置为：

```bash
cp -R tools/powershell/WinIslands ~/.local/share/powershell/Modules/
```

模块只走 `http://127.0.0.1:<端口>`，不依赖 Windows API，PowerShell Core 在 macOS 11 可直接使用。

如果系统禁止脚本运行，用：

```powershell
powershell -ExecutionPolicy Bypass -Command "Import-Module .\tools\powershell\WinIslands\WinIslands.psd1"
```

## 命令

| 命令 | 对应接口 | 说明 |
|---|---|---|
| `Get-WinIslandsHealth` | `GET /v1/health` | 服务是否在线 |
| `Get-WinIslandsStatus` | `GET /v1/status` | 位置、媒体、勿扰、活跃推送数 |
| `Send-WinIslandsPush` | `POST /v3/island/push` | 推送卡片（标题/正文/图标/进度/按钮/主题…） |
| `Update-WinIslandsPush` | `PATCH /v3/island/push/{id}` | 局部更新（进度、标题…） |
| `Get-WinIslandsPush` | `GET /v1/island/active` | 列出活跃卡片 |
| `Remove-WinIslandsPush` | `DELETE /v1/island/push/{id}` | 移除卡片 |
| `Invoke-WinIslandsAction` | `POST /v1/action` | 翻页 / 勿扰 / 显隐 / 歌词 / 设置 / 清空推送 |

端口默认 `9840`，可用 `-Port`、环境变量 `WINISLANDS_PORT` 覆盖；Token 用 `-Token` 或 `WINISLANDS_TOKEN`。

> 同一台机器上的 PowerShell / curl / Stream Deck 默认信任，不需要 Token；
> 如果手动填了「上岛 Token」，或从浏览器页面访问，则必须带 Token。

## 示例

```powershell
Import-Module .\tools\powershell\WinIslands\WinIslands.psd1

# 一条完成提示
Send-WinIslandsPush -Title '构建完成' -Body 'WinIslands.slnx 0 错误' -Type success -DurationSeconds 30

# 长任务：同一 Id 反复更新，结束时替换成完成态
$id = 'build-' + (Get-Date -Format HHmmss)
Send-WinIslandsPush -Id $id -Title '正在构建' -ProgressFrom 0 -ProgressTo 1 -ProgressDurationSeconds 60
Update-WinIslandsPush -Id $id -Title '构建完成 100%' -Progress 1 -Type success

# 带按钮
Send-WinIslandsPush -Title '日志已生成' -Button @{ label = '打开日志'; action = 'launch'; value = 'notepad.exe build.log' }

# 控制灵动岛
Invoke-WinIslandsAction -Action next-page
Get-WinIslandsStatus | Format-List
```

## 自检

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\powershell\Test-WinIslandsModule.ps1 -Port 9840
```

覆盖健康检查 → 推送 → 查询 → PATCH → 状态 → 动作 → 删除，任意一步失败都会以非零退出码结束。