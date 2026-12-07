using PackWhisper.Core.Compat;
using System.Text.Json;

namespace PackWhisper.Deployment;

public enum InstallKind { Installer, Portable, Development }

/// <summary>
/// <c>install.json</c> in the application folder: what is installed and which files belong
/// to which component, so an update or uninstall touches exactly those files.
/// </summary>
public sealed record InstallState
{
    public const string FileName = "install.json";

    public required string AppVersion { get; init; }
    public InstallKind Kind { get; init; } = InstallKind.Installer;
    public bool AllUsers { get; init; }
    public DateTimeOffset InstalledAt { get; init; } = DateTimeOffset.UtcNow;
    public List<InstalledComponent> Components { get; init; } = new();
    /// <summary>Choices made in the setup wizard that the app applies to its first settings profile.</summary>
    public SetupPreferences? Preferences { get; init; }

    public InstalledComponent? Component(string id) =>
        Components.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public static InstallState? TryLoad(string installDirectory)
    {
        var path = Path.Combine(installDirectory, FileName);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<InstallState>(File.ReadAllText(path), UpdateManifest.JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(string installDirectory)
    {
        var path = Path.Combine(installDirectory, FileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, UpdateManifest.JsonOptions));
        NetCompat.MoveFile(temp, path, overwrite: true); // atomic replace: never a half-written install.json
    }
}

/// <param name="Files">Paths relative to the install folder, with '/' separators.</param>
public sealed record InstalledComponent(string Id, string Version, List<string> Files);

/// <summary>Language and automatic update check chosen during setup (section 15, steps 1 and 6).</summary>
public sealed record SetupPreferences(string Language, bool AutoUpdateCheck);
