using PackWhisper.Capture.Processes;
using SharpPcap.LibPcap;

namespace PackWhisper.Capture.Live;

/// <summary>A ready-made capture filter shown as a button/menu item (A4). The label comes from i18n by id.</summary>
public sealed record CaptureFilterPreset(string Id, string Expression);

/// <summary>Result of validating a BPF expression. <see cref="Valid"/> is null when it could not be checked (no Npcap/libpcap).</summary>
public sealed record CaptureFilterCheck(bool? Valid, string? Error);

/// <summary>
/// Capture filters (A4) use the BPF (Berkeley Packet Filter) language that libpcap/Npcap
/// compile into a small program running inside the capture driver. Packets that don't
/// match are dropped before they ever reach PackWhisper: cheaper than the display filter
/// (G1), but what is filtered out is gone for good.
/// </summary>
public static class CaptureFilters
{
    /// <summary>BPF programs over this many ports get slow to compile and hard to read.</summary>
    public const int MaxAppPorts = 400;

    public static IReadOnlyList<CaptureFilterPreset> Presets { get; } =
    [
        // DNS uses UDP 53, and TCP 53 for large answers / zone transfers.
        new("dns", "port 53"),
        // Web: HTTP (80), HTTPS (443/tcp) and HTTP/3 over QUIC (443/udp).
        new("web", "tcp port 80 or tcp port 443 or udp port 443"),
        new("icmp", "icmp or icmp6"),
        // ARP and DHCP: how a computer joins a network (DHCP = UDP 67/68).
        new("lan", "arp or udp port 67 or udp port 68"),
        new("noWeb", "not (tcp port 80 or tcp port 443 or udp port 443)"),
    ];

    /// <summary>Compiles the expression without opening a device. Empty = "capture everything" = valid.</summary>
    public static CaptureFilterCheck Check(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return new(true, null);
        try
        {
            return PcapDevice.CheckFilter(expression, out var error) ? new(true, null) : new(false, Clean(error));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or BadImageFormatException)
        {
            return new(null, null); // Npcap/libpcap missing: the driver will check it on start
        }
    }

    /// <summary>
    /// "Only this application": a snapshot of the ports the app uses right now. Connections the
    /// app opens later use new ports and are not included; the UI says so.
    /// </summary>
    public static string? ForApplication(AppSockets app)
    {
        var tcp = app.TcpPorts.Take(MaxAppPorts).ToArray();
        var udp = app.UdpPorts.Take(Math.Max(0, MaxAppPorts - tcp.Length)).ToArray();
        var parts = new List<string>(2);
        if (tcp.Length > 0) parts.Add($"(tcp and ({Ports(tcp)}))");
        if (udp.Length > 0) parts.Add($"(udp and ({Ports(udp)}))");
        return parts.Count == 0 ? null : string.Join(" or ", parts);

        static string Ports(IEnumerable<int> ports) => string.Join(" or ", ports.Select(p => $"port {p}"));
    }

    /// <summary>libpcap prefixes errors with "can't parse filter expression: "; keep the useful part.</summary>
    private static string Clean(string? error)
    {
        if (string.IsNullOrWhiteSpace(error)) return "syntax error";
        var text = error.Trim();
        const string prefix = "can't parse filter expression:";
        var at = text.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        return at >= 0 ? text[(at + prefix.Length)..].Trim() : text;
    }
}
