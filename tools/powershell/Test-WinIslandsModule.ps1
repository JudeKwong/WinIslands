<#
.SYNOPSIS
    WinIslands PowerShell 模块端到端自检。
.DESCRIPTION
    对正在运行的 WinIslands 实例执行：健康检查 -> 推送 -> 查询 -> 局部更新 -> 删除 -> 状态 -> 动作。
    任意一步失败都会以非零退出码结束，可直接放进 CI。
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\powershell\Test-WinIslandsModule.ps1 -Port 9840
#>
[CmdletBinding()]
param(
    [int]$Port = 9840,
    [string]$ComputerName = '127.0.0.1',
    [string]$Token = '',
    [switch]$KeepCard
)

$ErrorActionPreference = 'Stop'
$modulePath = Join-Path $PSScriptRoot 'WinIslands\WinIslands.psd1'
Import-Module $modulePath -Force

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "断言失败：$Message" }
    Write-Host "  [ok] $Message" -ForegroundColor Green
}

$common = @{ Port = $Port; ComputerName = $ComputerName }
if (-not [string]::IsNullOrWhiteSpace($Token)) { $common.Token = $Token }

Write-Host "== 1/7 健康检查 ==" -ForegroundColor Cyan
$health = Get-WinIslandsHealth @common
Assert-True ($health.status -eq 'ok') "服务在线（$($health.app) $($health.version)）"

Write-Host "== 2/7 推送卡片 ==" -ForegroundColor Cyan
$id = 'ps-module-selftest-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$pushed = Send-WinIslandsPush @common -Id $id -Title 'PowerShell 模块自检' -Body '来自 tools\powershell 的端到端验证' `
    -Subtitle '自动化测试' -Type success -DurationSeconds 120 -Icon ([string][char]0xE73E) `
    -Button @(@{ label = '打开项目'; action = 'url'; value = 'https://github.com/JudeKwong/WinIslands' })
Assert-True ($pushed.id -eq $id) "推送成功，id=$($pushed.id)"
Assert-True ($pushed.position -ge 1) "队列位置 = $($pushed.position)"

Write-Host "== 3/7 查询活跃卡片 ==" -ForegroundColor Cyan
$active = @(Get-WinIslandsPush @common)
$mine = $active | Where-Object { $_.id -eq $id }
Assert-True ($null -ne $mine) "活跃列表中能找到刚推送的卡片（共 $($active.Count) 条）"
Assert-True ($mine.title -eq 'PowerShell 模块自检') "标题中文往返正确：$($mine.title)"

Write-Host "== 4/7 局部更新 ==" -ForegroundColor Cyan
$updated = Update-WinIslandsPush @common -Id $id -Title 'PowerShell 模块自检 60%' -Progress 0.6
Assert-True ($updated.id -eq $id) 'PATCH 更新成功'
$after = @(Get-WinIslandsPush @common) | Where-Object { $_.id -eq $id }
Assert-True ([Math]::Abs([double]$after.progress - 0.6) -lt 0.001) "进度已更新为 $($after.progress)"

Write-Host "== 5/7 读取状态 ==" -ForegroundColor Cyan
$status = Get-WinIslandsStatus @common
Assert-True ($null -ne $status) "状态可用：page=$($status.page) title=$($status.title)"

Write-Host "== 6/7 执行动作 ==" -ForegroundColor Cyan
$action = Invoke-WinIslandsAction @common -Action test-notification
Assert-True ($action.ok) 'test-notification 执行成功'

Write-Host "== 7/7 删除卡片 ==" -ForegroundColor Cyan
if ($KeepCard) {
    Write-Host "  [skip] -KeepCard 指定，保留卡片 $id" -ForegroundColor Yellow
}
else {
    $removed = Remove-WinIslandsPush @common -Id $id
    Assert-True ($removed.ok) '删除成功'
    $left = @(Get-WinIslandsPush @common) | Where-Object { $_.id -eq $id }
    Assert-True ($null -eq $left) '活跃列表中已不存在该卡片'
}

Write-Host ''
Write-Host '全部通过 ✔' -ForegroundColor Green
exit 0