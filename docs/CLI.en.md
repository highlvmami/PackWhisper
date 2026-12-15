# Command line

The `pwhisper` tool reads, splits, merges and summarises capture files without opening a window. Run `pwhisper help` for the full list of commands.

## Tab completion
Commands, options and the `stats` kinds complete with the Tab key. Add the script to your shell profile once.

PowerShell (in your `$PROFILE` file):

```powershell
pwhisper completion powershell | Out-String | Invoke-Expression
```

Bash (`~/.bashrc`):

```bash
source <(pwhisper completion bash)
```

Zsh (`~/.zshrc`):

```bash
source <(pwhisper completion zsh)
```

## PowerShell module
When the command line component is installed, the app folder contains the `PowerShell\PackWhisper` module. It returns objects instead of text.

```powershell
Import-Module "$env:LOCALAPPDATA\Programs\PackWhisper\PowerShell\PackWhisper"
Get-PwSummary .\capture.pcapng
Get-PwPacket .\capture.pcapng -Filter "dns" | Select-Object -First 10
Get-PwStatistic conversations .\capture.pcapng | Sort-Object bytes -Descending
Merge-PwCapture merged.pcapng a.pcapng, b.pcapng
```

Commands: `Get-PwSummary`, `Get-PwPacket`, `Get-PwStatistic`, `Get-PwInterface`, `Get-PwSubnet`, `Merge-PwCapture`, `Convert-PwCapture`, `Export-PwAnonymizedCapture`. The module looks for `pwhisper.exe` on the PATH and in the install folder.
