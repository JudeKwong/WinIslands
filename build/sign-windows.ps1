<#
.SYNOPSIS
Signs Windows release binaries with an Authenticode certificate and verifies the result.

Certificate input is read from environment variables so secrets never touch the repository:
  WINDOWS_CERTIFICATE_BASE64    Base64-encoded .pfx file
  WINDOWS_CERTIFICATE_PASSWORD  PFX password
  WINDOWS_TIMESTAMP_URL         Optional RFC 3161 timestamp URL

Every target must end up with a valid trusted signature and an RFC 3161 timestamp,
otherwise the script throws and the release job fails.
#>
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Path,

    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ([string]::IsNullOrWhiteSpace($env:WINDOWS_CERTIFICATE_BASE64)) {
    throw 'WINDOWS_CERTIFICATE_BASE64 is not configured.'
}
if ([string]::IsNullOrEmpty($env:WINDOWS_CERTIFICATE_PASSWORD)) {
    throw 'WINDOWS_CERTIFICATE_PASSWORD is not configured.'
}

$signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $signtool) {
    $roots = @(
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin",
        "$env:ProgramFiles\Windows Kits\10\bin"
    ) | Where-Object { Test-Path $_ }
    $signtool = Get-ChildItem $roots -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $signtool) {
    throw 'signtool.exe was not found. Install the Windows SDK or use a self-hosted signing runner.'
}

$timestamp = if ($env:WINDOWS_TIMESTAMP_URL) { $env:WINDOWS_TIMESTAMP_URL.Trim() } else { 'https://timestamp.digicert.com' }
$timestampUri = [Uri]$timestamp
if (-not $timestampUri.IsAbsoluteUri -or $timestampUri.Scheme -notin @('http', 'https')) {
    throw "WINDOWS_TIMESTAMP_URL must be an absolute HTTP(S) URL: $timestamp"
}

$targets = @($Path | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
if ($targets.Count -eq 0) {
    throw 'At least one signing target is required.'
}

$pfx = Join-Path ([IO.Path]::GetTempPath()) ("winislands-sign-" + [guid]::NewGuid().ToString('N') + '.pfx')
$results = @()
try {
    try {
        [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:WINDOWS_CERTIFICATE_BASE64))
    }
    catch {
        throw 'WINDOWS_CERTIFICATE_BASE64 is not valid base64.'
    }

    foreach ($file in $targets) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
            throw "Signing target not found: $file"
        }

        & $signtool sign /fd SHA256 /td SHA256 /tr $timestamp /f $pfx /p $env:WINDOWS_CERTIFICATE_PASSWORD $file
        if ($LASTEXITCODE -ne 0) { throw "Signing failed: $file" }

        & $signtool verify /pa /v $file
        if ($LASTEXITCODE -ne 0) { throw "Signature verification failed: $file" }

        $signature = Get-AuthenticodeSignature -LiteralPath $file
        if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
            throw "Authenticode status for $file is $($signature.Status), expected Valid."
        }
        if ($null -eq $signature.SignerCertificate) {
            throw "No signer certificate found on $file."
        }
        if ($null -eq $signature.TimeStamperCertificate) {
            throw "No RFC 3161 timestamp found on $file."
        }

        $results += [ordered]@{
            name = [IO.Path]::GetFileName($file)
            path = $file
            sha256 = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
            status = 'Valid'
            signerSubject = $signature.SignerCertificate.Subject
            signerThumbprint = $signature.SignerCertificate.Thumbprint
            signerNotBeforeUtc = $signature.SignerCertificate.NotBefore.ToUniversalTime().ToString('o')
            signerNotAfterUtc = $signature.SignerCertificate.NotAfter.ToUniversalTime().ToString('o')
            timestampSubject = $signature.TimeStamperCertificate.Subject
            timestampUrl = $timestamp
        }
        Write-Host "Verified Authenticode signature: $file"
    }
}
finally {
    if (Test-Path -LiteralPath $pfx) { Remove-Item -LiteralPath $pfx -Force }
}

if ($ReportPath) {
    $reportFullPath = [IO.Path]::GetFullPath($ReportPath)
    $reportDir = Split-Path -Parent $reportFullPath
    if ($reportDir) { New-Item -ItemType Directory -Force -Path $reportDir | Out-Null }
    $report = [ordered]@{
        schemaVersion = 1
        signedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        algorithm = 'SHA-256 / RFC 3161'
        files = $results
    }
    $report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $reportFullPath -Encoding utf8
    Write-Host "Signature report: $reportFullPath"
}
