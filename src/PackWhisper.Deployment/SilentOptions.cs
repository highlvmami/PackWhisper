namespace PackWhisper.Deployment;

/// <summary>
/// Command line of an unattended setup (item 27), for winget, scripts and managed installs.
/// <c>/S</c>, <c>/SILENT</c>, <c>/VERYSILENT</c>, <c>/QUIET</c> and the same with two dashes switch the wizard off.
/// Npcap is never installed this way; the setup only records that it is missing.
/// </summary>
public sealed class SilentOptions
{
    public bool Uninstall { get; private set; }
    public bool AllUsers { get; private set; }
    public string? InstallDirectory { get; private set; }
    /// <summary>Component ids from <c>--components a,b</c>; null means the recommended set.</summary>
    public IReadOnlyList<string>? Components { get; private set; }
    public bool Full { get; private set; }
    public bool DesktopShortcut { get; private set; } = true;
    public bool StartMenuShortcut { get; private set; } = true;
    public bool FileAssociations { get; private set; } = true;
    public bool AddToPath { get; private set; }
    public bool Launch { get; private set; }
    public bool DeleteData { get; private set; }
    public bool AcceptLicense { get; private set; }
    public string? Language { get; private set; }
    public string? OfflineDirectory { get; private set; }
    public IReadOnlyList<string> Unknown { get; private set; } = new List<string>();

    private static readonly string[] SilentFlags = ["/s", "/silent", "/verysilent", "/quiet", "/qn", "--silent", "--quiet", "-s", "-silent"];

    /// <summary>Null when the arguments do not ask for an unattended setup.</summary>
    public static SilentOptions? Parse(IReadOnlyList<string> args)
    {
        if (!args.Any(a => SilentFlags.Contains(a.ToLowerInvariant()))) return null;
        var o = new SilentOptions();
        var unknown = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var raw = args[i];
            var a = raw.ToLowerInvariant();
            string? Value()
            {
                var eq = raw.IndexOf('=');
                if (eq > 0) return raw.Substring(eq + 1).Trim('"');
                return i + 1 < args.Count ? args[++i] : null;
            }
            var name = a.Contains('=') ? a.Substring(0, a.IndexOf('=')) : a;
            if (SilentFlags.Contains(a)) continue;
            switch (name)
            {
                case "--uninstall": case "/uninstall": o.Uninstall = true; break;
                case "--all-users": case "/allusers": case "--machine": o.AllUsers = true; break;
                case "--dir": case "/dir": case "--install-dir": o.InstallDirectory = Value(); break;
                case "--components": case "/components":
                    o.Components = (Value() ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                    break;
                case "--full": o.Full = true; break;
                case "--no-desktop-shortcut": o.DesktopShortcut = false; break;
                case "--no-start-menu": o.StartMenuShortcut = false; break;
                case "--no-associations": o.FileAssociations = false; break;
                case "--add-to-path": o.AddToPath = true; break;
                case "--launch": o.Launch = true; break;
                case "--delete-data": o.DeleteData = true; break;
                case "--accept-license": case "/acceptlicense": o.AcceptLicense = true; break;
                case "--lang": case "/lang": o.Language = Value(); break;
                case "--offline": o.OfflineDirectory = Value(); break;
                default: unknown.Add(raw); break;
            }
        }
        o.Unknown = unknown;
        return o;
    }
}

/// <summary>Exit codes of an unattended setup.</summary>
public static class SilentExitCodes
{
    public const int Success = 0;
    public const int Failed = 1;
    public const int NoManifest = 2;
    public const int LicenseNotAccepted = 3;
    public const int BadArguments = 4;
    public const int NeedsAdministrator = 5;
    public const int NothingInstalled = 6;
}
