namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// Well-known protocol identifiers used to chain dissectors together.
/// A dissector announces the protocol of the bytes that follow its header
/// (<see cref="DissectionResult.NextProtocol"/>) and the pipeline picks the
/// dissector that claims that identifier.
/// </summary>
public static class ProtocolIds
{
    public const string Ethernet = "eth";
    public const string LinuxCooked = "sll";
    /// <summary>Raw IP link type: the version nibble decides between IPv4 and IPv6.</summary>
    public const string RawIp = "raw-ip";
    public const string Ipv4 = "ipv4";
    public const string Ipv6 = "ipv6";
    public const string Arp = "arp";
    public const string Icmp = "icmp";
    public const string Icmpv6 = "icmpv6";
    public const string Tcp = "tcp";
    public const string Udp = "udp";
    /// <summary>Bytes no dissector understood. Shown as "unknown protocol" in the UI.</summary>
    public const string Data = "data";
}
