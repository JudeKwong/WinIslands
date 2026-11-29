#requires -Version 5.1
<#
.SYNOPSIS
  校验 winget / Homebrew 清单与本地产物是否一致。
.DESCRIPTION
  读取 src/WinIslands/WinIslands.csproj 的版本号，核对 packaging/ 下清单的
  版本号、安装包文件名与 SHA-256 是否与 releases/<version>/ 中的文件一致。
  任一不一致即返回非零退出码。
#>
$ErrorActionPreference = 'Stop'
$root = if ($PSScriptRoot) { Split-Path -Parent $PSScriptRoot } else { (Get-Location).Path }
function Read-Utf8([string]$p) { [System.IO.File]::ReadAllText($p, [System.Text.Encoding]::UTF8) }
function Get-Sha256([string]$p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToUpperInvariant() }

$csproj = Read-Utf8 (Join-Path $root 'src\WinIslands\WinIslands.csproj')
$m = [regex]::Match($csproj, '<Version>([^<]+)</Version>')
if (-not $m.Success) { throw 'Cannot read <Version> from csproj' }
$version = $m.Groups[1].Value.Trim()
Write-Output "Version: $version"

$releaseDir = Join-Path $root "releases\$version"
if (-not (Test-Path -LiteralPath $releaseDir)) { $releaseDir = Join-Path (Split-Path -Parent $root) "releases\$version" }
if (-not (Test-Path -LiteralPath $releaseDir)) { throw "Release folder not found: $releaseDir" }

$exeName = "WinIslands-$version-for-Windows.exe"
$armName = "WinIslands-$version-for-MacOS-Apple-Silicon.dmg"
$intelName = "WinIslands-$version-for-MacOS-Intel.dmg"
$expected = [ordered]@{}
foreach ($name in @($exeName, $armName, $intelName)) {
    $path = Join-Path $releaseDir $name
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing local artifact: $path" }
    $expected[$name] = Get-Sha256 $path
    Write-Output ("  {0}  {1}" -f $name, $expected[$name])
}

$failed = 0
function Check([string]$label, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Output "PASS  $label" }
    else { $script:failed++; Write-Output "FAIL  $label :: $detail" }
}

$wingetDir = Join-Path $root 'packaging\winget'
$installerYaml = Read-Utf8 (Join-Path $wingetDir 'JudeKwong.WinIslands.installer.yaml')
$versionYaml = Read-Utf8 (Join-Path $wingetDir 'JudeKwong.WinIslands.yaml')
$localeYaml = Read-Utf8 (Join-Path $wingetDir 'JudeKwong.WinIslands.locale.en-US.yaml')

foreach ($pair in @(@('winget version', $versionYaml), @('winget installer', $installerYaml), @('winget locale', $localeYaml))) {
    $hasVersion = $pair[1] -match "PackageVersion:\s*$([regex]::Escape($version))\b"
    Check "$($pair[0]) PackageVersion" $hasVersion "expected $version"
}
$urlMatch = [regex]::Match($installerYaml, 'InstallerUrl:\s*(\S+)')
Check 'winget InstallerUrl filename' ($urlMatch.Success -and $urlMatch.Groups[1].Value.EndsWith("/$exeName")) ($urlMatch.Groups[1].Value)
$shaMatch = [regex]::Match($installerYaml, 'InstallerSha256:\s*([0-9A-Fa-f]{64})')
Check 'winget InstallerSha256' ($shaMatch.Success -and $shaMatch.Groups[1].Value.ToUpperInvariant() -eq $expected[$exeName]) ($shaMatch.Groups[1].Value)

$caskPath = Join-Path $root 'packaging\homebrew\Casks\winislands.rb'
$cask = Read-Utf8 $caskPath
Check 'cask version' ($cask -match "version\s+`"$([regex]::Escape($version))`"") 'version mismatch'
Check 'cask Apple Silicon url' ($cask.Contains("WinIslands-#{version}-for-MacOS-Apple-Silicon.dmg")) 'url missing'
Check 'cask Intel url' ($cask.Contains("WinIslands-#{version}-for-MacOS-Intel.dmg")) 'url missing'
$shas = [regex]::Matches($cask, 'sha256\s+"([0-9a-fA-F]{64})"') | ForEach-Object { $_.Groups[1].Value.ToUpperInvariant() }
Check 'cask sha256 count' ($shas.Count -eq 2) "found $($shas.Count)"
Check 'cask Apple Silicon sha256' ($shas -contains $expected[$armName]) 'mismatch'
Check 'cask Intel sha256' ($shas -contains $expected[$intelName]) 'mismatch'

if ($failed -gt 0) { Write-Output "RESULT: FAIL ($failed)"; exit 1 }
Write-Output 'RESULT: PASS'


