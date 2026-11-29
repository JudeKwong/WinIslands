@{
    RootModule        = 'WinIslands.psm1'
    ModuleVersion     = '1.0.0'
    GUID              = 'b0f3c1de-6a4a-4f1b-9a52-5c2f3f1d8a11'
    Author            = 'JudeKwong'
    CompanyName       = 'WinIslands'
    Copyright         = '(c) WinIslands. All rights reserved.'
    Description       = 'WinIslands 上岛 API 的 PowerShell 客户端：推送卡片、更新/删除、查询状态与执行岛内动作。'
    PowerShellVersion = '5.1'
    CompatiblePSEditions = @('Desktop', 'Core')
    FunctionsToExport = @(
        'Get-WinIslandsHealth',
        'Get-WinIslandsStatus',
        'Get-WinIslandsPush',
        'Send-WinIslandsPush',
        'Update-WinIslandsPush',
        'Remove-WinIslandsPush',
        'Invoke-WinIslandsAction'
    )
    CmdletsToExport   = @()
    VariablesToExport = @()
    AliasesToExport   = @('Send-IslandPush')
    PrivateData = @{
        PSData = @{
            Tags         = @('WinIslands', 'Island', 'API', 'Windows', 'macOS')
            ProjectUri   = 'https://github.com/JudeKwong/WinIslands'
            ReleaseNotes = '1.0.0 - 首个版本：推送/更新/删除/状态/动作。'
        }
    }
}