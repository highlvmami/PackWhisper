using System.Buffers.Binary;
using System.Net;

namespace PackWhisper.Dissectors;

internal static class Formatting
{
    public static string Mac(ReadOnlySpan<byte> bytes) =>
        string.Join(':', bytes[..6].ToArray().Select(b => b.ToString("x2")));

    public static string Hex(int value, int digits) => "0x" + value.ToString("x" + digits);

    public static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    public static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    public static IPAddress Ip(ReadOnlySpan<byte> data, int offset, int length) => new(data.Slice(offset, length));

    /// <summary>Well-known EtherType names (IEEE registry).</summary>
    public static string EtherTypeName(int etherType) => etherType switch
    {
        0x0800 => "IPv4",
        0x0806 => "ARP",
        0x86DD => "IPv6",
        0x8100 => "802.1Q VLAN",
        0x88CC => "LLDP",
        _ => "?",
    };

    /// <summary>IANA "Assigned Internet Protocol Numbers" — the IPv4 protocol / IPv6 next header field.</summary>
    public static string IpProtocolName(int protocol) => protocol switch
    {
        0 => "IPv6 Hop-by-Hop",
        1 => "ICMP",
        2 => "IGMP",
        6 => "TCP",
        17 => "UDP",
        41 => "IPv6",
        43 => "IPv6 Routing",
        44 => "IPv6 Fragment",
        47 => "GRE",
        50 => "ESP",
        51 => "AH",
        58 => "ICMPv6",
        59 => "No Next Header",
        60 => "IPv6 Destination Options",
        89 => "OSPF",
        112 => "VRRP",
        _ => "?",
    };

    public static string? IpProtocolId(int protocol) => protocol switch
    {
        1 => Plugin.Abstractions.ProtocolIds.Icmp,
        6 => Plugin.Abstractions.ProtocolIds.Tcp,
        17 => Plugin.Abstractions.ProtocolIds.Udp,
        58 => Plugin.Abstractions.ProtocolIds.Icmpv6,
        2 => Plugin.Abstractions.ProtocolIds.Igmp,
        47 => Plugin.Abstractions.ProtocolIds.Gre,
        50 => Plugin.Abstractions.ProtocolIds.Esp,
        51 => Plugin.Abstractions.ProtocolIds.Ah,
        89 => Plugin.Abstractions.ProtocolIds.Ospf,
        112 => Plugin.Abstractions.ProtocolIds.Vrrp,
        4 => Plugin.Abstractions.ProtocolIds.Ipv4,
        41 => Plugin.Abstractions.ProtocolIds.Ipv6,
        _ => null,
    };
}
