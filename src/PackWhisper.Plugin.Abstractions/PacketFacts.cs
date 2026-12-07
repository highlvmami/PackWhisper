using System.Net;

namespace PackWhisper.Plugin.Abstractions;

/// <summary>TCP control bits (RFC 793 + RFC 3168 ECN bits).</summary>
[Flags]
public enum TcpFlags : ushort
{
    None = 0,
    Fin = 0x001,
    Syn = 0x002,
    Rst = 0x004,
    Psh = 0x008,
    Ack = 0x010,
    Urg = 0x020,
    Ece = 0x040,
    Cwr = 0x080,
    Ns = 0x100,
}

/// <summary>
/// Typed, commonly needed facts about a packet, filled in by dissectors while they
/// walk the layers. Core uses these (instead of parsing display strings) to build
/// connection keys, summaries and later <c>NetEvent</c>s. Plugins may store their own
/// facts in <see cref="Extra"/>.
/// </summary>
public sealed class PacketFacts
{
    public string? SourceMac { get; set; }
    public string? DestinationMac { get; set; }

    public int? IpVersion { get; set; }
    public IPAddress? SourceAddress { get; set; }
    public IPAddress? DestinationAddress { get; set; }
    /// <summary>IPv4 TTL or IPv6 hop limit.</summary>
    public int? TimeToLive { get; set; }
    /// <summary>IP protocol number / IPv6 final next-header (6 = TCP, 17 = UDP ...).</summary>
    public int? IpProtocolNumber { get; set; }

    /// <summary>Transport protocol id (<see cref="ProtocolIds.Tcp"/>, <see cref="ProtocolIds.Udp"/> ...).</summary>
    public string? Transport { get; set; }
    public int? SourcePort { get; set; }
    public int? DestinationPort { get; set; }

    public TcpFlags? TcpFlags { get; set; }
    /// <summary>Raw (absolute) sequence number. Relative numbers are computed by connection tracking (B1).</summary>
    public uint? TcpSequenceNumber { get; set; }
    public uint? TcpAcknowledgmentNumber { get; set; }
    public int? TcpWindow { get; set; }
    public int? TcpMss { get; set; }
    public int? TcpWindowScale { get; set; }

    /// <summary>Bytes carried above the transport layer (TCP/UDP payload length).</summary>
    public int? PayloadLength { get; set; }
    /// <summary>Absolute offset of the transport payload in the frame.</summary>
    public int? PayloadOffset { get; set; }

    /// <summary>Highest-level protocol identified so far (used for the "Protocol" column).</summary>
    public string? TopProtocol { get; set; }

    /// <summary>
    /// Application messages decoded from this packet (a DNS answer, an ARP request ...).
    /// Core turns each into a <see cref="MessageEvent"/>; plugins can add their own message types.
    /// </summary>
    public List<IProtocolMessage> Messages { get; } = new();

    /// <summary>Free-form facts contributed by plugins. Key convention: <c>pluginId.name</c>.</summary>
    public Dictionary<string, object> Extra { get; } = new(StringComparer.Ordinal);
}
