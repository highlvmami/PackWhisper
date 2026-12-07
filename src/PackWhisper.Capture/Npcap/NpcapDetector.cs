using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;

namespace PackWhisper.Capture.Npcap;

/// <summary>
/// Looks at the real system: Npcap's registry keys and whether wpcap.dll loads.
/// Never throws — a missing driver must not crash the app (H2).
/// </summary>
public static class NpcapDetector
{
    public static NpcapStatus Detect() => NpcapStatusEvaluator.Evaluate(Probe(), NpcapRequirements.MinimumVersion);

    public static NpcapProbe Probe()
    {
        var isWindows = OperatingSystem.IsWindows();
        Version? registryVersion = null;
        var adminOnly = false;
        var elevated = false;
        if (isWindows)
        {
            registryVersion = ReadRegistryVersion();
            adminOnly = ReadAdminOnly();
            elevated = IsElevated();
        }

        string? libraryVersion = null;
        string? loadError = null;
        // Loading wpcap.dll while Npcap is AdminOnly and we're not elevated works, but listing
        // devices fails; the version call itself is safe in every state.
        if (!isWindows || registryVersion is not null || File.Exists(WpcapPath()))
        {
            try
            {
                var text = SharpPcap.Pcap.Version;
                // SharpPcap reports a missing library as a message instead of throwing.
                if (NpcapStatusEvaluator.LooksLoaded(text)) libraryVersion = text;
                else loadError = text;
            }
            catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException)
            {
                loadError = ex.GetBaseException().Message;
            }
        }

        return new NpcapProbe(isWindows, registryVersion, adminOnly, elevated, libraryVersion, loadError);
    }

    private static string WpcapPath() =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Npcap", "wpcap.dll")
            : string.Empty;

    [SupportedOSPlatform("windows")]
    private static Version? ReadRegistryVersion()
    {
        try
        {
            // The Npcap installer registers itself as "NpcapInst" in the uninstall list.
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\NpcapInst")
                ?? Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\NpcapInst");
            return key?.GetValue("DisplayVersion") is string text && Version.TryParse(text, out var v) ? v : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool ReadAdminOnly()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\npcap\Parameters");
            return key?.GetValue("AdminOnly") is int value && value != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Process architecture string for diagnostics.</summary>
    public static string Architecture => RuntimeInformation.ProcessArchitecture.ToString();
}
