# PackWhisper PowerShell module. It wraps pwhisper.exe and returns objects instead of text.
# Import with: Import-Module PackWhisper

function Get-PwExecutable {
    $cmd = Get-Command pwhisper -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $local = Join-Path $env:LOCALAPPDATA 'Programs\PackWhisper\pwhisper.exe'
    if (Test-Path $local) { return $local }
    throw 'pwhisper.exe was not found. Install the command line component with PackWhisper Setup or add its folder to PATH.'
}

function Invoke-Pw {
    param([string[]]$Arguments)
    $exe = Get-PwExecutable
    $output = & $exe @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "pwhisper failed with exit code ${LASTEXITCODE}: $($output -join [Environment]::NewLine)"
    }
    return $output
}

function Resolve-PwFile {
    param([string]$Path)
    (Resolve-Path -LiteralPath $Path -ErrorAction Stop).ProviderPath
}

function Get-PwSummary {
    <# .SYNOPSIS Totals, speed and quality of a capture file. #>
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0, ValueFromPipelineByPropertyName)][Alias('FullName')][string]$Path)
    process { (Invoke-Pw @('summary', (Resolve-PwFile $Path), '--json') | Out-String) | ConvertFrom-Json }
}

function Get-PwPacket {
    <# .SYNOPSIS Packets of a capture file as objects. Use -Filter for a PackWhisper filter expression. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipelineByPropertyName)][Alias('FullName')][string]$Path,
        [string]$Filter
    )
    process {
        $arguments = @('read', (Resolve-PwFile $Path), '--json')
        if ($Filter) { $arguments += @('--filter', $Filter) }
        (Invoke-Pw $arguments | Out-String) | ConvertFrom-Json
    }
}

function Get-PwStatistic {
    <# .SYNOPSIS A statistics table: hierarchy, conversations, endpoints, lengths, dns or http. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][ValidateSet('hierarchy', 'conversations', 'endpoints', 'lengths', 'dns', 'http')][string]$Kind,
        [Parameter(Mandatory, Position = 1, ValueFromPipelineByPropertyName)][Alias('FullName')][string]$Path
    )
    process { (Invoke-Pw @('stats', $Kind, (Resolve-PwFile $Path), '--json') | Out-String) | ConvertFrom-Json }
}

function Get-PwInterface {
    <# .SYNOPSIS Capture interfaces known to Npcap. #>
    [CmdletBinding()] param()
    (Invoke-Pw @('interfaces', '--json') | Out-String) | ConvertFrom-Json
}

function Get-PwSubnet {
    <# .SYNOPSIS Subnet calculator, for example Get-PwSubnet 192.168.1.10/24. #>
    [CmdletBinding()] param([Parameter(Mandatory, Position = 0)][string]$Cidr)
    (Invoke-Pw @('subnet', $Cidr, '--json') | Out-String) | ConvertFrom-Json
}

function Merge-PwCapture {
    <# .SYNOPSIS Merge several captures into one file, ordered by time. #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Destination,
        [Parameter(Mandatory, Position = 1)][string[]]$Path,
        [switch]$Append
    )
    $arguments = @('merge', $Destination) + @($Path | ForEach-Object { Resolve-PwFile $_ })
    if ($Append) { $arguments += '--append' }
    if ($PSCmdlet.ShouldProcess($Destination, 'Write merged capture')) { Invoke-Pw $arguments }
}

function Convert-PwCapture {
    <# .SYNOPSIS Convert between pcap and pcapng, chosen by the extension of the destination. #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Path,
        [Parameter(Mandatory, Position = 1)][string]$Destination
    )
    if ($PSCmdlet.ShouldProcess($Destination, 'Write converted capture')) { Invoke-Pw @('convert', (Resolve-PwFile $Path), $Destination) }
}

function Export-PwAnonymizedCapture {
    <# .SYNOPSIS Write a shareable copy with pseudonymised addresses. Payload is removed unless -KeepPayload is given. #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Path,
        [Parameter(Mandatory, Position = 1)][string]$Destination,
        [switch]$KeepPayload
    )
    $arguments = @('anonymize', (Resolve-PwFile $Path), $Destination)
    if ($KeepPayload) { $arguments += '--keep-payload' }
    if ($PSCmdlet.ShouldProcess($Destination, 'Write anonymised capture')) { Invoke-Pw $arguments }
}

Export-ModuleMember -Function Get-PwSummary, Get-PwPacket, Get-PwStatistic, Get-PwInterface, Get-PwSubnet, Merge-PwCapture, Convert-PwCapture, Export-PwAnonymizedCapture
