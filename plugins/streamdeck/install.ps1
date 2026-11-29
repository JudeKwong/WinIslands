<#
.SYNOPSIS
    安装 WinIslands Stream Deck 插件。
.DESCRIPTION
    把 com.judekwong.winislands.sdPlugin 复制到 Stream Deck 的插件目录。
    不会结束或重启 Stream Deck 进程；如正在运行，重启后生效。
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File plugins\streamdeck\install.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File plugins\streamdeck\install.ps1 -TargetDir D:\Temp\Plugins
#>
[CmdletBinding()]
param(
    [string]$TargetDir = (Join-Path $env:APPDATA 'Elgato\StreamDeck\Plugins'),
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'com.judekwong.winislands.sdPlugin'
if (-not (Test-Path (Join-Path $source 'manifest.json'))) { throw "找不到插件源目录：$source" }

$dest = Join-Path $TargetDir 'com.judekwong.winislands.sdPlugin'
if ((Test-Path $dest) -and -not $Force) {
    Write-Host "目标已存在：$dest" -ForegroundColor Yellow
    Write-Host "加 -Force 覆盖（会先重命名为 *.bak-时间戳，不直接删除）。" -ForegroundColor Yellow
    exit 1
}
if (Test-Path $dest) {
    $bak = "$dest.bak-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
    Rename-Item -LiteralPath $dest -NewName (Split-Path $bak -Leaf)
    Write-Host "旧版本已重命名为 $(Split-Path $bak -Leaf)" -ForegroundColor DarkGray
}

New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null
Copy-Item -LiteralPath $source -Destination $dest -Recurse
Write-Host "已安装到 $dest" -ForegroundColor Green
Write-Host '请重启 Stream Deck 以加载插件。' -ForegroundColor Cyan