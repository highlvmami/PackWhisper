namespace PackWhisper.Core.Settings;

/// <summary>
/// Persistent settings with named profiles (O4). Stage 1 ships the storage and the
/// "default" profile; the profile UI, the built-in "lesson/analysis/presentation"
/// profiles and import/export are completed in stage 14.
/// </summary>
public interface ISettingsStore
{
    public const string DefaultProfile = "default";

    Task<string> GetActiveProfileAsync(CancellationToken ct = default);
    Task SetActiveProfileAsync(string profile, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListProfilesAsync(CancellationToken ct = default);

    /// <summary>Removes a profile (never the default one). Returns false when it did not exist.</summary>
    Task<bool> DeleteProfileAsync(string profile, CancellationToken ct = default);

    /// <summary>Settings of the active profile.</summary>
    Task<AppSettings> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);

    /// <summary>Resets the active profile to <see cref="AppSettings.Defaults"/>.</summary>
    Task<AppSettings> ResetAsync(CancellationToken ct = default);
}
