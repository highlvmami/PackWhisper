namespace PackWhisper.Capture.Live;

/// <summary>
/// Picks the default interface and orders the list so the most likely choice is on top
/// (A1: "the interface with an active internet connection is selected by default").
/// </summary>
public static class InterfaceRanking
{
    private static readonly string[] VirtualHints =
        ["virtual", "vmware", "hyper-v", "vethernet", "virtualbox", "vpn", "tap-", "wan miniport", "bluetooth", "docker", "wsl"];

    public static bool LooksVirtual(string friendlyName, string description) =>
        VirtualHints.Any(h => friendlyName.Contains(h, StringComparison.OrdinalIgnoreCase)
                              || description.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Marks exactly one interface as default (if any is usable) and sorts best-first.</summary>
    public static IReadOnlyList<CaptureInterfaceInfo> Rank(IEnumerable<CaptureInterfaceInfo> interfaces, string? preferredId = null)
    {
        var list = interfaces.ToList();
        var best = list
            .Where(i => i.IsUp && i.Kind != InterfaceKind.Loopback)
            .OrderByDescending(i => i.Id == preferredId && i.HasGateway)
            .ThenByDescending(i => i.HasGateway)
            .ThenByDescending(i => i.Kind is InterfaceKind.WiFi or InterfaceKind.Ethernet)
            .ThenByDescending(i => i.Addresses.Count > 0)
            .ThenByDescending(i => i.BytesReceived ?? 0)
            .FirstOrDefault();

        return list
            .Select(i => i with { IsDefault = best is not null && i.Id == best.Id })
            .OrderByDescending(i => i.IsDefault)
            .ThenByDescending(i => i.IsUp)
            .ThenByDescending(i => i.HasGateway)
            .ThenBy(i => i.Kind == InterfaceKind.Loopback)
            .ThenBy(i => i.Kind == InterfaceKind.Virtual)
            .ThenBy(i => i.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }
}
