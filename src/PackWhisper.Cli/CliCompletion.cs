using System.Text;

namespace PackWhisper.Cli;

/// <summary>Builds tab completion scripts for the shells people use. The command list lives here once so the scripts and the tests agree.</summary>
public static class CliCompletion
{
    public static readonly string[] Commands =
        ["help", "version", "npcap", "interfaces", "read", "summary", "stats", "anonymize", "merge", "split", "shift", "convert", "capture", "subnet", "completion"];

    public static readonly string[] StatKinds = ["hierarchy", "conversations", "endpoints", "lengths", "dns", "http"];

    public static readonly string[] Shells = ["powershell", "bash", "zsh"];

    /// <summary>Options that belong to each command (an empty list means the command has none).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Options = new Dictionary<string, string[]>
    {
        ["interfaces"] = ["--json"],
        ["read"] = ["--filter", "--json", "--csv", "--fields"],
        ["summary"] = ["--json"],
        ["stats"] = ["--json", "--csv"],
        ["anonymize"] = ["--keep-payload"],
        ["merge"] = ["--append"],
        ["split"] = ["--packets", "--seconds"],
        ["shift"] = ["--by"],
        ["capture"] = ["--out", "--filter", "--seconds", "--count", "--ring-files", "--ring-packets", "--ring-seconds"],
        ["subnet"] = ["--json"],
        ["completion"] = [],
    };

    public static string? Generate(string shell) => shell.ToLowerInvariant() switch
    {
        "powershell" or "pwsh" => PowerShell(),
        "bash" => Bash(),
        "zsh" => Zsh(),
        _ => null,
    };

    private static string PowerShell()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# PackWhisper tab completion. Add this line to your PowerShell profile:");
        sb.AppendLine("#   pwhisper completion powershell | Out-String | Invoke-Expression");
        sb.AppendLine("Register-ArgumentCompleter -Native -CommandName pwhisper -ScriptBlock {");
        sb.AppendLine("    param($wordToComplete, $commandAst, $cursorPosition)");
        sb.AppendLine("    $words = @($commandAst.CommandElements | ForEach-Object { $_.ToString() })");
        sb.AppendLine($"    $commands = @({Quote(Commands)})");
        sb.AppendLine("    $options = @{");
        foreach (var (command, list) in Options)
            sb.AppendLine($"        '{command}' = @({Quote(list)})");
        sb.AppendLine("    }");
        sb.AppendLine($"    $statKinds = @({Quote(StatKinds)})");
        sb.AppendLine($"    $shells = @({Quote(Shells)})");
        sb.AppendLine("    $command = if ($words.Count -gt 1 -and $words[1] -notlike '-*') { $words[1] } else { $null }");
        sb.AppendLine("    $candidates = if ($null -eq $command -or ($words.Count -eq 2 -and $wordToComplete -eq $command)) { $commands }");
        sb.AppendLine("    elseif ($wordToComplete -like '-*') { @($options[$command]) + '--en' }");
        sb.AppendLine("    elseif ($command -eq 'stats' -and $words.Count -le 3) { $statKinds }");
        sb.AppendLine("    elseif ($command -eq 'completion') { $shells }");
        sb.AppendLine("    else { @() }");
        sb.AppendLine("    $candidates | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object {");
        sb.AppendLine("        [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string Bash()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# PackWhisper tab completion. Add this line to ~/.bashrc:");
        sb.AppendLine("#   source <(pwhisper completion bash)");
        sb.AppendLine("_pwhisper() {");
        sb.AppendLine("  local cur=\"${COMP_WORDS[COMP_CWORD]}\" command=\"${COMP_WORDS[1]}\"");
        sb.AppendLine("  if [ \"$COMP_CWORD\" -eq 1 ]; then");
        sb.AppendLine($"    COMPREPLY=($(compgen -W \"{string.Join(' ', Commands)}\" -- \"$cur\"))");
        sb.AppendLine("    return");
        sb.AppendLine("  fi");
        sb.AppendLine("  if [[ \"$cur\" == -* ]]; then");
        sb.AppendLine("    case \"$command\" in");
        foreach (var (command, list) in Options.Where(o => o.Value.Length > 0))
            sb.AppendLine($"      {command}) COMPREPLY=($(compgen -W \"{string.Join(' ', list)} --en\" -- \"$cur\")) ;;");
        sb.AppendLine("      *) COMPREPLY=($(compgen -W \"--en\" -- \"$cur\")) ;;");
        sb.AppendLine("    esac");
        sb.AppendLine("    return");
        sb.AppendLine("  fi");
        sb.AppendLine($"  if [ \"$command\" = stats ] && [ \"$COMP_CWORD\" -eq 2 ]; then COMPREPLY=($(compgen -W \"{string.Join(' ', StatKinds)}\" -- \"$cur\")); return; fi");
        sb.AppendLine($"  if [ \"$command\" = completion ]; then COMPREPLY=($(compgen -W \"{string.Join(' ', Shells)}\" -- \"$cur\")); return; fi");
        sb.AppendLine("  COMPREPLY=($(compgen -f -- \"$cur\"))");
        sb.AppendLine("}");
        sb.AppendLine("complete -F _pwhisper pwhisper");
        return sb.ToString();
    }

    private static string Zsh()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# PackWhisper tab completion. Add this line to ~/.zshrc:");
        sb.AppendLine("#   source <(pwhisper completion zsh)");
        sb.AppendLine("autoload -Uz compinit && compinit");
        sb.AppendLine("_pwhisper() {");
        sb.AppendLine($"  local -a commands=({string.Join(' ', Commands)})");
        sb.AppendLine("  if (( CURRENT == 2 )); then _describe 'command' commands; return; fi");
        sb.AppendLine("  case \"${words[2]}\" in");
        foreach (var (command, list) in Options.Where(o => o.Value.Length > 0))
            sb.AppendLine($"    {command}) if [[ \"${{words[CURRENT]}}\" == -* ]]; then compadd -- {string.Join(' ', list)} --en; else _files; fi ;;");
        sb.AppendLine($"    stats) if (( CURRENT == 3 )); then compadd -- {string.Join(' ', StatKinds)}; else _files; fi ;;");
        sb.AppendLine($"    completion) compadd -- {string.Join(' ', Shells)} ;;");
        sb.AppendLine("    *) _files ;;");
        sb.AppendLine("  esac");
        sb.AppendLine("}");
        sb.AppendLine("compdef _pwhisper pwhisper");
        return sb.ToString();
    }

    private static string Quote(IEnumerable<string> items) => string.Join(", ", items.Select(i => $"'{i}'"));
}
