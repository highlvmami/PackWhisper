using System.Text.Json;
using PackWhisper.Deployment;

namespace PackWhisper.Installer.Setup;

public enum WizardMode { Install, Update, Repair, Modify, Uninstall }

/// <summary>
/// Every choice made in the wizard. Serialisable so an all-users install can relaunch the
/// installer elevated (UAC only when needed) and continue exactly where the user was.
/// </summary>
public sealed class WizardState
{
    public string Language { get; set; } = InstallerText.Language;
    public WizardMode Mode { get; set; } = WizardMode.Install;
    public SetupType SetupType { get; set; } = SetupType.Recommended;
    public HashSet<string> Selection { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool AllUsers { get; set; }
    public string InstallDirectory { get; set; } = "";
    public bool DesktopShortcut { get; set; } = true;
    public bool StartMenuShortcut { get; set; } = true;
    public bool FileAssociations { get; set; } = true;
    public bool AddToPath { get; set; }
    public bool LaunchAfterInstall { get; set; } = true;
    public bool AutoUpdateCheck { get; set; } = true;
    public bool NpcapSkipped { get; set; }
    public bool DeleteUserData { get; set; }
    public bool LicenseAccepted { get; set; }
    /// <summary>Folder of the offline full package, when installing without internet.</summary>
    public string? OfflineDirectory { get; set; }
    public string? ResumeAtPage { get; set; }

    public string Save()
    {
        var path = Path.Combine(Path.GetTempPath(), $"packwhisper-setup-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(this, UpdateManifest.JsonOptions));
        return path;
    }

    public static WizardState? TryLoad(string path)
    {
        try
        {
            var state = JsonSerializer.Deserialize<WizardState>(File.ReadAllText(path), UpdateManifest.JsonOptions);
            File.Delete(path);
            return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
