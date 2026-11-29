#Requires -Version 5.1
<#
.SYNOPSIS
    WinIslands 上岛 API 的 PowerShell 客户端模块。
.DESCRIPTION
    用 PowerShell 把卡片推到 WinIslands 灵动岛、查询状态、执行岛内动作，
    也可以删除 / 局部更新已推送的卡片。全部请求只发往本机（或你指定的主机）。
.NOTES
    端口默认读取环境变量 WINISLANDS_PORT，其次为 9840；
    Token 默认读取环境变量 WINISLANDS_TOKEN。
    仓库文档：docs/IslandAPI.md
#>

Set-StrictMode -Version Latest

$script:DefaultPort = 9840
$script:DefaultTimeout = 10

function Resolve-WinIslandsPort {
    param([int]$Port)
    if ($Port -gt 0) { return $Port }
    $envPort = 0
    if ([int]::TryParse([string]$env:WINISLANDS_PORT, [ref]$envPort) -and $envPort -gt 0) { return $envPort }
    return $script:DefaultPort
}

function Resolve-WinIslandsToken {
    param([string]$Token)
    if (-not [string]::IsNullOrWhiteSpace($Token)) { return $Token }
    if (-not [string]::IsNullOrWhiteSpace($env:WINISLANDS_TOKEN)) { return $env:WINISLANDS_TOKEN }
    return ''
}

function Invoke-WinIslandsApi {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [ValidateSet('GET', 'POST', 'PATCH', 'DELETE')][string]$Method = 'GET',
        $Body,
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 10
    )

    $resolvedPort = Resolve-WinIslandsPort -Port $Port
    $resolvedToken = Resolve-WinIslandsToken -Token $Token
    $uri = 'http://{0}:{1}{2}' -f $ComputerName, $resolvedPort, $Path

    $headers = @{}
    if (-not [string]::IsNullOrWhiteSpace($resolvedToken)) { $headers['X-WinIslands-Token'] = $resolvedToken }

    $params = @{
        Uri         = $uri
        Method      = $Method
        Headers     = $headers
        TimeoutSec  = $TimeoutSec
        ErrorAction = 'Stop'
    }
    if ($null -ne $Body) {
        $json = if ($Body -is [string]) { $Body } else { ConvertTo-Json -InputObject $Body -Depth 10 -Compress }
        # Windows PowerShell 5.1 默认用 ANSI 发送字符串正文，中文会乱码；统一用 UTF-8 字节。
        $params['Body'] = [System.Text.Encoding]::UTF8.GetBytes($json)
        $params['ContentType'] = 'application/json; charset=utf-8'
    }

    try {
        return Invoke-RestMethod @params
    }
    catch {
        $status = $null
        $detail = ''
        if ($null -ne $_.Exception.Response) {
            try { $status = [int]$_.Exception.Response.StatusCode } catch { $status = $null }
            try {
                $reader = New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())
                $detail = $reader.ReadToEnd()
                $reader.Dispose()
            }
            catch { $detail = '' }
        }

        $hint = ''
        if ($status -eq 401) { $hint = '（需要 Token：请用 -Token 参数或设置 WINISLANDS_TOKEN 环境变量）' }
        elseif ($null -eq $status) { $hint = '（无法连接，请确认 WinIslands 正在运行且「上岛 API」已启用，端口正确）' }

        $message = 'WinIslands API 请求失败：{0} {1} -> {2}{3}' -f $Method, $uri, ($(if ($null -ne $status) { "HTTP $status" } else { $_.Exception.Message })), $hint
        if (-not [string]::IsNullOrWhiteSpace($detail)) { $message += " `n响应：$detail" }
        throw $message
    }
}

function Get-WinIslandsHealth {
    <#
    .SYNOPSIS
        检查 WinIslands 上岛 API 是否在线。
    .EXAMPLE
        Get-WinIslandsHealth -Port 9840
    #>
    [CmdletBinding()]
    param(
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 5
    )
    return Invoke-WinIslandsApi -Path '/v1/health' -Port $Port -ComputerName $ComputerName -Token $Token -TimeoutSec $TimeoutSec
}

function Get-WinIslandsStatus {
    <#
    .SYNOPSIS
        读取当前位置、媒体、勿扰等实时状态（对应 GET /v1/status）。
    .EXAMPLE
        Get-WinIslandsStatus | Format-List
    #>
    [CmdletBinding()]
    param(
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 5
    )
    return Invoke-WinIslandsApi -Path '/v1/status' -Port $Port -ComputerName $ComputerName -Token $Token -TimeoutSec $TimeoutSec
}

function Send-WinIslandsPush {
    <#
    .SYNOPSIS
        推送一张卡片到 WinIslands 灵动岛（对应 POST /v3/island/push）。
    .DESCRIPTION
        支持标题、正文、图标、进度、颜色主题、按钮、动态进度、心跳续期等 v3 字段。
        传同一个 -Id 会更新原卡片而不是新增。
    .EXAMPLE
        Send-WinIslandsPush -Title '外卖送达' -Body '订单已到前台' -Icon ([char]0xE7F4) -DurationSeconds 30

    .EXAMPLE
        Send-WinIslandsPush -Title '正在导出' -Id 'export-1' -ProgressFrom 0 -ProgressTo 1 -ProgressDurationSeconds 45

    .EXAMPLE
        Send-WinIslandsPush -Title '构建完成' -Type success -Button @{ label='打开日志'; action='launch'; value='notepad.exe build.log' }
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true, Position = 0)][string]$Title,
        [string]$Body,
        [string]$Subtitle,
        [string]$Icon,
        [ValidateSet('info', 'success', 'warning', 'error')][string]$Type,
        [ValidateSet('high', 'normal', 'low')][string]$Priority,
        [ValidateSet('dark', 'light', 'auto')][string]$Theme,
        [string]$Accent,
        [string]$Id,
        [double]$Progress = -1,
        [int]$DurationSeconds = 0,
        [double]$ProgressFrom = -1,
        [double]$ProgressTo = -1,
        [int]$ProgressDurationSeconds = 0,
        [int]$HeartbeatSeconds = 0,
        [string]$Image,
        [hashtable[]]$Button,
        [hashtable]$Click,
        [hashtable]$InputObject,
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 10
    )

    $payload = @{ title = $Title }
    if (-not [string]::IsNullOrWhiteSpace($Body)) { $payload.body = $Body }
    if (-not [string]::IsNullOrWhiteSpace($Subtitle)) { $payload.subtitle = $Subtitle }
    if (-not [string]::IsNullOrWhiteSpace($Icon)) { $payload.icon = $Icon }
    if ($PSBoundParameters.ContainsKey('Type')) { $payload.type = $Type }
    if ($PSBoundParameters.ContainsKey('Priority')) { $payload.priority = $Priority }
    if ($PSBoundParameters.ContainsKey('Theme')) { $payload.theme = $Theme }
    if (-not [string]::IsNullOrWhiteSpace($Accent)) { $payload.accent = $Accent }
    if (-not [string]::IsNullOrWhiteSpace($Id)) { $payload.id = $Id }
    if ($Progress -ge 0) { $payload.progress = [Math]::Min(1.0, [Math]::Max(0.0, $Progress)) }
    if ($DurationSeconds -gt 0) { $payload.duration_seconds = $DurationSeconds }
    if ($ProgressFrom -ge 0) { $payload.progress_from = $ProgressFrom }
    if ($ProgressTo -ge 0) { $payload.progress_to = $ProgressTo }
    if ($ProgressDurationSeconds -gt 0) { $payload.progress_duration_seconds = $ProgressDurationSeconds }
    if ($HeartbeatSeconds -gt 0) { $payload.heartbeat_seconds = $HeartbeatSeconds }
    if (-not [string]::IsNullOrWhiteSpace($Image)) { $payload.image = $Image }
    if ($null -ne $Button -and $Button.Count -gt 0) { $payload.buttons = @($Button) }
    if ($null -ne $Click) { $payload.click = $Click }
    if ($null -ne $InputObject) { $payload.input = $InputObject }

    return Invoke-WinIslandsApi -Path '/v3/island/push' -Method POST -Body $payload `
        -Port $Port -ComputerName $ComputerName -Token $Token -TimeoutSec $TimeoutSec
}

function Update-WinIslandsPush {
    <#
    .SYNOPSIS
        局部更新一张已推送的卡片（对应 PATCH /v3/island/push/{id}）。
    .DESCRIPTION
        只发送出现的字段，其余字段（含过期时间、队列位置）保持不变。
    .EXAMPLE
        Update-WinIslandsPush -Id 'export-1' -Title '正在导出 60%' -Progress 0.6
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true, Position = 0)][string]$Id,
        [string]$Title,
        [string]$Body,
        [string]$Subtitle,
        [string]$Icon,
        [ValidateSet('info', 'success', 'warning', 'error')][string]$Type,
        [ValidateSet('high', 'normal', 'low')][string]$Priority,
        [string]$Accent,
        [double]$Progress = -1,
        [int]$DurationSeconds = 0,
        [int]$HeartbeatSeconds = 0,
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 10
    )

    $payload = @{}
    if ($PSBoundParameters.ContainsKey('Title')) { $payload.title = $Title }
    if ($PSBoundParameters.ContainsKey('Body')) { $payload.body = $Body }
    if ($PSBoundParameters.ContainsKey('Subtitle')) { $payload.subtitle = $Subtitle }
    if ($PSBoundParameters.ContainsKey('Icon')) { $payload.icon = $Icon }
    if ($PSBoundParameters.ContainsKey('Type')) { $payload.type = $Type }
    if ($PSBoundParameters.ContainsKey('Priority')) { $payload.priority = $Priority }
    if ($PSBoundParameters.ContainsKey('Accent')) { $payload.accent = $Accent }
    if ($Progress -ge 0) { $payload.progress = [Math]::Min(1.0, [Math]::Max(0.0, $Progress)) }
    if ($DurationSeconds -gt 0) { $payload.duration_seconds = $DurationSeconds }
    if ($HeartbeatSeconds -gt 0) { $payload.heartbeat_seconds = $HeartbeatSeconds }

    if ($payload.Count -eq 0) { throw 'Update-WinIslandsPush 至少需要一个要更新的字段。' }

    $path = '/v3/island/push/' + [Uri]::EscapeDataString($Id)
    return Invoke-WinIslandsApi -Path $path -Method PATCH -Body $payload `
        -Port $Port -ComputerName $ComputerName -Token $Token -TimeoutSec $TimeoutSec
}

function Get-WinIslandsPush {
    <#
    .SYNOPSIS
        列出当前活跃的推送卡片（对应 GET /v1/island/active）。
    .EXAMPLE
        Get-WinIslandsPush | Select-Object id, title, progress
    #>
    [CmdletBinding()]
    param(
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 5
    )
    return Invoke-WinIslandsApi -Path '/v1/island/active' -Port $Port -ComputerName $ComputerName -Token $Token -TimeoutSec $TimeoutSec
}

function Remove-WinIslandsPush {
    <#
    .SYNOPSIS
        移除一张推送卡片（对应 DELETE /v1/island/push/{id}）。
    .EXAMPLE
        Remove-WinIslandsPush -Id 'export-1'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true, Position = 0)][string]$Id,
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 5
    )
    $path = '/v1/island/push/' + [Uri]::EscapeDataString($Id)
    return Invoke-WinIslandsApi -Path $path -Method DELETE -Port $Port -ComputerName $ComputerName -Token $Token -TimeoutSec $TimeoutSec
}

function Invoke-WinIslandsAction {
    <#
    .SYNOPSIS
        让灵动岛执行一个动作（对应 POST /v1/action）。
    .PARAMETER Action
        toggle-dnd | toggle-visible | next-page | prev-page | open-settings | open-lyrics | clear-pushes | test-notification
    .EXAMPLE
        Invoke-WinIslandsAction -Action next-page
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true, Position = 0)]
        [ValidateSet('toggle-dnd', 'toggle-visible', 'next-page', 'prev-page', 'open-settings', 'open-lyrics', 'clear-pushes', 'test-notification')]
        [string]$Action,
        [int]$Port,
        [string]$ComputerName = '127.0.0.1',
        [string]$Token,
        [int]$TimeoutSec = 5
    )
    return Invoke-WinIslandsApi -Path '/v1/action' -Method POST -Body @{ action = $Action } `
        -Port $Port -ComputerName $ComputerName -Token $Token -TimeoutSec $TimeoutSec
}


Set-Alias -Name Send-IslandPush -Value Send-WinIslandsPush
Export-ModuleMember -Function Get-WinIslandsHealth, Get-WinIslandsStatus, Get-WinIslandsPush,
    Send-WinIslandsPush, Update-WinIslandsPush, Remove-WinIslandsPush, Invoke-WinIslandsAction
