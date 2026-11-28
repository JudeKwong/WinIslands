<#
.SYNOPSIS
    Fails the build when the combined Cobertura line/branch coverage is below
    the pinned floor.

.DESCRIPTION
    Run after `dotnet test --collect:"XPlat Code Coverage"`. The script sums
    every coverage.cobertura.xml under -ResultsDirectory, validates that each
    report carries sane counters, and exits non-zero when the report is
    missing, unparsable or below threshold. Thresholds are pinned slightly
    below the measured baseline so ordinary refactors do not trip the gate,
    while a real coverage regression still fails it.
#>
[CmdletBinding()]
param(
    [string]$ResultsDirectory = 'coverage',
    [double]$LineThreshold = 30.0,
    [double]$BranchThreshold = 21.0
)

$ErrorActionPreference = 'Stop'

function Fail([string]$message) {
    Write-Host "::error::$message"
    Write-Host "COVERAGE GATE FAILED: $message"
    exit 1
}

if (-not (Test-Path -LiteralPath $ResultsDirectory)) {
    Fail "coverage directory '$ResultsDirectory' does not exist; run dotnet test with --collect:`"XPlat Code Coverage`" first."
}

$reports = @(Get-ChildItem -LiteralPath $ResultsDirectory -Recurse -Filter 'coverage.cobertura.xml' -File -ErrorAction SilentlyContinue)
if ($reports.Count -eq 0) {
    Fail "no coverage.cobertura.xml found under '$ResultsDirectory'."
}

$linesCovered = 0L
$linesValid = 0L
$branchesCovered = 0L
$branchesValid = 0L

foreach ($report in $reports) {
    try {
        [xml]$xml = Get-Content -LiteralPath $report.FullName -Raw -Encoding UTF8
    }
    catch {
        Fail "cannot parse '$($report.FullName)': $($_.Exception.Message)"
    }

    $roots = @($xml.SelectNodes('/coverage'))
    if ($roots.Count -eq 0) {
        Fail "'$($report.FullName)' is not a Cobertura report (missing /coverage root)."
    }

    foreach ($root in $roots) {
        $pairs = @(
            @{ Name = 'lines-covered';    Value = $root.GetAttribute('lines-covered');    Target = 'lines' },
            @{ Name = 'lines-valid';      Value = $root.GetAttribute('lines-valid');      Target = 'lines' },
            @{ Name = 'branches-covered'; Value = $root.GetAttribute('branches-covered'); Target = 'branches' },
            @{ Name = 'branches-valid';   Value = $root.GetAttribute('branches-valid');   Target = 'branches' }
        )

        $parsed = @{}
        foreach ($pair in $pairs) {
            $number = 0L
            if (-not [long]::TryParse($pair.Value, [ref]$number) -or $number -lt 0) {
                Fail "'$($report.FullName)' has an invalid $($pair.Name) attribute ('$($pair.Value)')."
            }
            $parsed[$pair.Name] = $number
        }

        if ($parsed['lines-valid'] -le 0 -or $parsed['branches-valid'] -le 0) {
            Fail "'$($report.FullName)' reports no coverable lines or branches."
        }
        if ($parsed['lines-covered'] -gt $parsed['lines-valid']) {
            Fail "'$($report.FullName)' reports more covered lines than valid lines."
        }
        if ($parsed['branches-covered'] -gt $parsed['branches-valid']) {
            Fail "'$($report.FullName)' reports more covered branches than valid branches."
        }

        $linesCovered += $parsed['lines-covered']
        $linesValid += $parsed['lines-valid']
        $branchesCovered += $parsed['branches-covered']
        $branchesValid += $parsed['branches-valid']
    }
}

if ($linesValid -le 0 -or $branchesValid -le 0) {
    Fail 'aggregated coverage counters are empty.'
}

$lineRate = 100.0 * $linesCovered / $linesValid
$branchRate = 100.0 * $branchesCovered / $branchesValid

Write-Host ('Reports: {0}' -f $reports.Count)
Write-Host ('Lines:    {0}/{1} ({2:N2}%), required {3:N2}%' -f $linesCovered, $linesValid, $lineRate, $LineThreshold)
Write-Host ('Branches: {0}/{1} ({2:N2}%), required {3:N2}%' -f $branchesCovered, $branchesValid, $branchRate, $BranchThreshold)

$failures = @()
if ($lineRate -lt $LineThreshold) {
    $failures += ('line coverage {0:N2}% is below {1:N2}%' -f $lineRate, $LineThreshold)
}
if ($branchRate -lt $BranchThreshold) {
    $failures += ('branch coverage {0:N2}% is below {1:N2}%' -f $branchRate, $BranchThreshold)
}

if ($failures.Count -gt 0) {
    Fail ($failures -join '; ')
}

Write-Host 'COVERAGE GATE PASSED'
exit 0
