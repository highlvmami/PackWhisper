using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>Convenience access to the built-in dissector set (used by tests and the CLI).</summary>
public static class BuiltInDissectors
{
    public static IReadOnlyList<IProtocolDissector> Create() =>
    [
        new NullLoopbackDissector(),
        new EthernetDissector(),
        new RawIpDissector(),
        new Ipv4Dissector(),
        new Ipv6Dissector(),
        new TcpDissector(),
        new UdpDissector(),
        new ArpDissector(),
        new IcmpDissector(),
        new DnsDissector(),
        new DhcpDissector(),
        new Dhcpv6Dissector(),
        new SsdpDissector(),
        new Smb2Dissector(),
        new QuicDissector(),
        new TlsDissector(),
        new HttpDissector(),
    ];

    /// <summary>Stream analyzers for protocols spread over several TCP segments (TLS hellos, HTTP).</summary>
    public static IReadOnlyList<IStreamAnalyzer> CreateStreamAnalyzers() =>
    [
        new TlsStreamAnalyzer(),
        new HttpStreamAnalyzer(),
    ];

    internal const string Version = "1.2.0";
}
