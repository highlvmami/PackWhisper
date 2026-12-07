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
    ];

    internal const string Version = "1.0.0";
}
