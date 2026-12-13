<#
.SYNOPSIS
  Cleans local build caches and old release folders without touching source.

.DESCRIPTION
  Removes repository build outputs (bin/obj and macos/build) and release-version
  folders other than -KeepVersion. -DryRun only prints the planned deletions.

  Safety:
  - Never removes the repository root build/ directory (it contains source scripts).
  - Every recursive delete target is resolved and checked against its allowed root.
  - Source files and the current release folder are never deleted.
#>
[CmdletBinding()]
param(
    [string]$RepositoryRoot = '',
    [string]$ReleasesRoot = '',
    [string]$KeepVersion = '3.2.5',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
    $RepositoryRoot = if ($PSScriptRoot) { Split-Path -Parent $PSScriptRoot } else { (Get-Location).Path }
}
if ([string]::IsNullOrWhiteSpace($ReleasesRoot)) {
    $ReleasesRoot = Join-Path (Split-Path -Parent ([System.IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\', '/'))) 'releases'
}
$repo = [System.IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\', '/')
$releases = [System.IO.Path]::GetFullPath($ReleasesRoot).TrimEnd('\', '/')

$trackedRaw = (& git -C $repo ls-files -z) -join ''
if ($LASTEXITCODE -ne 0) { throw "git ls-files failed for repository: $repo" }
$trackedFiles = @($trackedRaw -split "`0" | Where-Object { $_ })

function Test-TrackedUnder([string]$Path) {
    $relative = $Path.Substring($repo.Length).TrimStart('\', '/').Replace('\', '/')
    $prefix = $relative.TrimEnd('/') + '/'
    foreach ($file in $trackedFiles) {
        if ($file.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Assert-UnderRoot([string]$Path, [string]$Root, [string]$Label) {
    $resolved = [System.IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $prefix = $Root.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if (-not $resolved.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Unsafe $Label path outside allowed root: $resolved (root: $Root)"
    }
    return $resolved
}

function Remove-Target([string]$Path, [string]$Kind) {
    $resolved = Assert-UnderRoot $Path $repo $Kind
    if (-not (Test-Path -LiteralPath $resolved -PathType Container)) { return }
    if (Test-TrackedUnder $resolved) { Write-Host "[skip]  contains Git-tracked source: $resolved"; return }
    if ($DryRun) {
        Write-Host "[dry-run] remove $Kind $resolved"
        return
    }
    Write-Host "[remove] $Kind $resolved"
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

if (-not (Test-Path -LiteralPath $repo -PathType Container)) { throw "Repository root not found: $repo" }
if (-not (Test-Path -LiteralPath $releases -PathType Container)) { throw "Releases root not found: $releases" }
if ($KeepVersion -notmatch '^\d+\.\d+\.\d+$') { throw "KeepVersion must be MAJOR.MINOR.PATCH: $KeepVersion" }

$buildTargets = [System.Collections.Generic.List[string]]::new()
$generated = Get-ChildItem -LiteralPath $repo -Directory -Recurse -Force -ErrorAction SilentlyContinue |
    Where-Object {
        $_.FullName -notmatch '[\\/]\.git([\\/]|$)' -and
        $_.FullName -notmatch '[\\/]releases([\\/]|$)' -and
        $_.Name -in @('bin', 'obj')
    }

foreach ($dir in ($generated | Sort-Object { $_.FullName.Length })) {
    $covered = $false
    foreach ($existing in $buildTargets) {
        if ($dir.FullName.StartsWith($existing + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
            $covered = $true
            break
        }
    }
    if (-not $covered) { $buildTargets.Add($dir.FullName) }
}

$macBuild = Join-Path $repo 'macos\build'
if (Test-Path -LiteralPath $macBuild -PathType Container) { $buildTargets.Add($macBuild) }

Write-Host "Repository: $repo"
Write-Host "Releases:   $releases"
Write-Host "Keep:       $KeepVersion"
Write-Host "Mode:       $(if ($DryRun) { 'DRY RUN' } else { 'APPLY' })"
Write-Host ''
Write-Host 'Build cache targets:'
if ($buildTargets.Count -eq 0) { Write-Host '  (none)' }
foreach ($target in ($buildTargets | Sort-Object -Unique)) { Remove-Target $target 'build-cache' }

Write-Host ''
Write-Host 'Old release folders:'
$releaseTargets = [System.Collections.Generic.List[string]]::new()
foreach ($dir in Get-ChildItem -LiteralPath $releases -Directory -Force) {
    if ($dir.Name -eq $KeepVersion) { continue }
    if ($dir.Name -match '^\d+\.\d+\.\d+$' -or $dir.Name -match '(?i)beta') {
        $releaseTargets.Add($dir.FullName)
    } else {
        Write-Host "  [skip] unrecognized folder: $($dir.FullName)"
    }
}
if ($releaseTargets.Count -eq 0) { Write-Host '  (none)' }
foreach ($target in $releaseTargets) {
    $resolved = Assert-UnderRoot $target $releases 'release-folder'
    if ($DryRun) {
        Write-Host "[dry-run] remove release-folder $resolved"
    } else {
        Write-Host "[remove] release-folder $resolved"
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

Write-Host ''
Write-Host 'Kept release files:'
$keepDir = Join-Path $releases $KeepVersion
if (Test-Path -LiteralPath $keepDir -PathType Container) {
    Get-ChildItem -LiteralPath $keepDir -File -Force | ForEach-Object { Write-Host "  $($_.FullName)" }
} else {
    Write-Host "  (current release folder not present yet: $keepDir)"
}

Write-Host ''
Write-Host "Planned/removed build cache folders: $($buildTargets.Count)"
Write-Host "Planned/removed old release folders: $($releaseTargets.Count)"
if ($DryRun) { Write-Host 'Dry run complete. Nothing was deleted.' }
