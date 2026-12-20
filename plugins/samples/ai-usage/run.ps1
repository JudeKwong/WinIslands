# AI Agent 用量 — WinIslands 本地组件插件
# 汇总本机各 AI Agent 今天消耗的 token：DSH（成本账本）、Codex（会话 rollout）、Claude Code（projects）。
# 可选：配置 DeepSeek API Key 后显示官方余额；没配置时用 DSH 账本里的余额快照。
# 只读取用量数字，不读取、不上传任何对话内容。

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'SilentlyContinue'

function Format-Tokens([double]$n) {
    if ($n -ge 1e9) { return ('{0:0.0}B' -f ($n / 1e9)) }
    if ($n -ge 1e7) { return ('{0:0}M' -f ($n / 1e6)) }
    if ($n -ge 1e6) { return ('{0:0.0}M' -f ($n / 1e6)) }
    if ($n -ge 1e3) { return ('{0:0}k' -f ($n / 1e3)) }
    return [string][long]$n
}

$today = (Get-Date).Date
$agents = @()
$balanceText = $null
$balanceTip = $null

# ── DSH：成本账本按天汇总（input/output/cacheRead/cacheWrite/calls/costCny）──
$dshBalance = $null
$ledgerPath = Join-Path $env:USERPROFILE '.dsh\storages\cost-meter\ledger.json'
if (Test-Path -LiteralPath $ledgerPath) {
    try {
        $ledger = [IO.File]::ReadAllText($ledgerPath) | ConvertFrom-Json
        $prop = $ledger.days.PSObject.Properties[$today.ToString('yyyy-MM-dd')]
        if ($prop -and $prop.Value) {
            $d = $prop.Value
            $tokens = [double]$d.input + [double]$d.output + [double]$d.cacheRead + [double]$d.cacheWrite
            if ($tokens -gt 0) {
                $agents += [pscustomobject]@{
                    Name = 'DSH'; Tokens = $tokens; Calls = [long]$d.calls; CostCny = [double]$d.costCny
                }
            }
        }
        if ($ledger.balanceRef -and $ledger.balanceRef.at) {
            $at = [DateTimeOffset]::FromUnixTimeMilliseconds([long]$ledger.balanceRef.at).LocalDateTime
            if (($today - $at.Date).TotalDays -le 1) { $dshBalance = $ledger.balanceRef }
        }
    } catch { }
}

# ── Codex：~/.codex/sessions/**/*.jsonl 里的 token_usage_record ──
$codexRoot = Join-Path $env:USERPROFILE '.codex\sessions'
if (Test-Path -LiteralPath $codexRoot) {
    $tokens = [double]0
    $calls = 0
    $files = Get-ChildItem -LiteralPath $codexRoot -Recurse -File -Filter '*.jsonl' |
        Where-Object { $_.LastWriteTime.Date -ge $today.AddDays(-1) }
    foreach ($f in $files) {
        foreach ($line in [IO.File]::ReadLines($f.FullName)) {
            if ($line.IndexOf('"token_usage_record"') -lt 0) { continue }
            try { $o = $line | ConvertFrom-Json } catch { continue }
            if ($o.type -ne 'token_usage_record' -or -not $o.timestamp) { continue }
            try { $ts = [DateTimeOffset]::Parse($o.timestamp, [Globalization.CultureInfo]::InvariantCulture) } catch { continue }
            if ($ts.LocalDateTime.Date -ne $today) { continue }
            if ($o.payload.usage.total_tokens) { $tokens += [double]$o.payload.usage.total_tokens }
            $calls++
        }
    }
    if ($calls -gt 0) {
        $agents += [pscustomobject]@{ Name = 'Codex'; Tokens = $tokens; Calls = $calls; CostCny = $null }
    }
}

# ── Claude Code：~/.claude/projects/<项目>/*.jsonl 里 assistant 消息的 usage ──
$claudeRoot = Join-Path $env:USERPROFILE '.claude\projects'
if (Test-Path -LiteralPath $claudeRoot) {
    $tokens = [double]0
    $calls = 0
    $files = Get-ChildItem -LiteralPath $claudeRoot -Recurse -File -Filter '*.jsonl' |
        Where-Object { $_.LastWriteTime.Date -ge $today.AddDays(-1) }
    foreach ($f in $files) {
        foreach ($line in [IO.File]::ReadLines($f.FullName)) {
            if ($line.IndexOf('"usage"') -lt 0 -or $line.IndexOf('"assistant"') -lt 0) { continue }
            try { $o = $line | ConvertFrom-Json } catch { continue }
            if ($o.type -ne 'assistant' -or -not $o.message.usage -or -not $o.timestamp) { continue }
            try { $ts = [DateTimeOffset]::Parse($o.timestamp, [Globalization.CultureInfo]::InvariantCulture) } catch { continue }
            if ($ts.LocalDateTime.Date -ne $today) { continue }
            $u = $o.message.usage
            $tokens += [double]$u.input_tokens + [double]$u.output_tokens +
                       [double]$u.cache_creation_input_tokens + [double]$u.cache_read_input_tokens
            $calls++
        }
    }
    if ($calls -gt 0) {
        $agents += [pscustomobject]@{ Name = 'Claude'; Tokens = $tokens; Calls = $calls; CostCny = $null }
    }
}

# ── DeepSeek 余额：有 Key 走官方接口，否则用 DSH 账本快照 ──
$apiKey = $env:WINISLANDS_PLUGIN_CONFIG_DEEPSEEK_API_KEY
if (-not [string]::IsNullOrWhiteSpace($apiKey)) {
    try {
        $r = Invoke-RestMethod -Uri 'https://api.deepseek.com/user/balance' -TimeoutSec 12 `
            -Headers @{ Authorization = ('Bearer ' + $apiKey.Trim()) }
        $info = $r.balance_infos | Select-Object -First 1
        if ($info -and $info.total_balance) {
            $sym = '¥'
            if ($info.currency -and $info.currency -ne 'CNY') { $sym = '$' }
            $balanceText = $sym + ([math]::Round([double]$info.total_balance, 2).ToString('0.00'))
            $balanceTip = 'DeepSeek 余额（官方接口）'
        }
    } catch { }
}
if (-not $balanceText -and $dshBalance) {
    $sym = '¥'
    if ($dshBalance.currency -and $dshBalance.currency -ne 'CNY') { $sym = '$' }
    $balanceText = $sym + ([math]::Round([double]$dshBalance.total, 2).ToString('0.00'))
    $at = [DateTimeOffset]::FromUnixTimeMilliseconds([long]$dshBalance.at).LocalDateTime
    $balanceTip = ('DeepSeek 余额快照 · 来自 DSH 账本 ' + $at.ToString('MM-dd HH:mm'))
}

# ── 输出组件 ──
$components = @()
$total = ($agents | Measure-Object -Property Tokens -Sum).Sum
if ($total -and $total -gt 0) {
    $parts = @()
    foreach ($a in $agents) {
        $s = $a.Name + ' ' + (Format-Tokens $a.Tokens)
        if ($a.Calls -gt 0) { $s += ' · ' + ('{0:N0}' -f $a.Calls) + ' 次' }
        if ($a.CostCny -and $a.CostCny -gt 0) { $s += ' · ¥' + [math]::Round($a.CostCny, 2) }
        $parts += $s
    }
    $components += [ordered]@{
        id               = 'ai-usage'
        text             = 'AI ' + (Format-Tokens $total)
        icon             = '📊'
        tooltip          = '今日 AI 用量：' + ($parts -join ' · ')
        order            = 40
        show_when_playing = $true
        show_when_idle   = $true
    }
}
if ($balanceText) {
    $components += [ordered]@{
        id               = 'deepseek-balance'
        text             = $balanceText
        icon             = '💰'
        tooltip          = $balanceTip
        order            = 41
        show_when_playing = $true
        show_when_idle   = $true
    }
}

[ordered]@{ components = $components } | ConvertTo-Json -Depth 6 -Compress