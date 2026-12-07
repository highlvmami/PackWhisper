namespace PackWhisper.Capture.Npcap;

public enum NpcapState
{
    /// <summary>Driver present, library loads, user may capture.</summary>
    Ready,
    NotInstalled,
    VersionTooOld,
    /// <summary>Npcap was installed with "restrict to administrators"; app must be restarted elevated.</summary>
    AdminRequired,
    /// <summary>Installed according to the registry but wpcap.dll failed to load (broken install).</summary>
    LoadFailed,
}

/// <summary>
/// Result of the Npcap check (H2). Everything except live capture works regardless of
/// the state; the UI uses <see cref="State"/> to show the matching Turkish/English guidance.
/// </summary>
public sealed record NpcapStatus(
    NpcapState State,
    Version? InstalledVersion,
    Version MinimumVersion,
    bool AdminOnly,
    bool IsElevated,
    string? LibraryVersion,
    string? Detail)
{
    public bool CanCapture => State == NpcapState.Ready;

    public const string DownloadPage = "https://npcap.com/#download";
}

/// <summary>Raw facts gathered from the system; evaluated by <see cref="NpcapStatusEvaluator"/>.</summary>
/// <param name="IsWindows">On Linux/macOS libpcap plays Npcap's role (developer convenience only).</param>
/// <param name="RegistryVersion">Version written by the Npcap installer, null when not installed.</param>
/// <param name="AdminOnly">Npcap "AdminOnly" option.</param>
/// <param name="IsElevated">Current process runs as administrator.</param>
/// <param name="LibraryVersion">pcap_lib_version() text, null when the library could not be loaded.</param>
/// <param name="LoadError">Why loading failed.</param>
public sealed record NpcapProbe(
    bool IsWindows,
    Version? RegistryVersion,
    bool AdminOnly,
    bool IsElevated,
    string? LibraryVersion,
    string? LoadError);

public static class NpcapRequirements
{
    /// <summary>
    /// Oldest Npcap we accept. Stage 2 lets manifest.json override this (npcap.minVersion).
    /// </summary>
    public static Version MinimumVersion { get; } = new(1, 70);
}

/// <summary>Pure decision logic, kept separate from registry/DLL access so it can be unit-tested.</summary>
public static class NpcapStatusEvaluator
{
    public static NpcapStatus Evaluate(NpcapProbe probe, Version minimumVersion)
    {
        var version = probe.RegistryVersion ?? ParseLibraryVersion(probe.LibraryVersion);
        NpcapState state;
        if (probe.IsWindows && probe.RegistryVersion is null && probe.LibraryVersion is null)
        {
            state = NpcapState.NotInstalled;
        }
        else if (!probe.IsWindows && probe.LibraryVersion is null)
        {
            state = NpcapState.NotInstalled;
        }
        else if (probe.IsWindows && version is not null && version < minimumVersion)
        {
            state = NpcapState.VersionTooOld;
        }
        else if (probe.AdminOnly && !probe.IsElevated)
        {
            state = NpcapState.AdminRequired;
        }
        else if (probe.LibraryVersion is null)
        {
            state = NpcapState.LoadFailed;
        }
        else
        {
            state = NpcapState.Ready;
        }

        return new NpcapStatus(state, version, minimumVersion, probe.AdminOnly, probe.IsElevated,
            probe.LibraryVersion, probe.LoadError);
    }

    /// <summary>True when the pcap_lib_version() text comes from a loaded library.</summary>
    public static bool LooksLoaded(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        text!.IndexOf("can't be identified", StringComparison.OrdinalIgnoreCase) < 0 &&
        (text.IndexOf("Npcap", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("libpcap", StringComparison.OrdinalIgnoreCase) >= 0);

    /// <summary>Extracts "1.79" from "Npcap version 1.79, based on libpcap version 1.10.4".</summary>
    public static Version? ParseLibraryVersion(string? text)
    {
        if (text is null) return null;
        const string marker = "Npcap version ";
        var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;
        var rest = text[(index + marker.Length)..];
        var end = rest.IndexOfAny([',', ' ']);
        return Version.TryParse(end < 0 ? rest : rest[..end], out var v) ? v : null;
    }
}
