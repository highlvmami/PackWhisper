@{
    RootModule        = 'PackWhisper.psm1'
    ModuleVersion     = '0.18.0'
    GUID              = '3b1f5c0e-6d52-4d0a-9e1b-7a4b2c8f9d10'
    Author            = 'highlvmami'
    Description       = 'PowerShell commands for reading and processing capture files with the pwhisper command line tool.'
    PowerShellVersion = '5.1'
    FunctionsToExport = @(
        'Get-PwSummary', 'Get-PwPacket', 'Get-PwStatistic', 'Get-PwInterface', 'Get-PwSubnet',
        'Merge-PwCapture', 'Convert-PwCapture', 'Export-PwAnonymizedCapture'
    )
    CmdletsToExport   = @()
    VariablesToExport = @()
    AliasesToExport   = @()
}
