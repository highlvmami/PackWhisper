using System.Net;

namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// Kinds of "what happened" events. A <see cref="NetEvent"/> describes meaning
/// (a handshake completed, a DNS answer arrived) rather than raw bytes.
/// Produced from stage 3 on; declared now so plugins can target the final contract.
/// </summary>
public enum NetEventKind
{
    DnsQuery, DnsResponse,
    TcpSyn, TcpSynAck, TcpHandshakeComplete, TcpData, TcpAck, TcpDuplicateAck, TcpRetransmission,
    TcpZeroWindow, TcpWindowUpdate, TcpFin, TcpReset, TcpConnectionClosed,
    TcpFastRetransmission, TcpOutOfOrder,
    TlsClientHello, TlsServerHello, QuicDetected,
    HttpRequest, HttpResponse,
    ArpRequest, ArpReply,
    IcmpEchoRequest, IcmpEchoReply, IcmpTimeExceeded, IcmpDestinationUnreachable, IcmpOther,
    DhcpDiscover, DhcpOffer, DhcpRequest, DhcpAck, DhcpOther,
    UdpDatagram, RttSample, SuspiciousActivity,
    /// <summary>The certificate a TLS 1.2 (or older) server sent in the clear.</summary>
    TlsCertificate,
}

/// <summary>Direction relative to this computer.</summary>
public enum TrafficDirection { Unknown, Outbound, Inbound, Local }

/// <summary>Connection 5-tuple. Normalised by Core so both directions map to the same id.</summary>
public sealed record ConnectionId(string Transport, IPAddress AddressA, int PortA, IPAddress AddressB, int PortB)
{
    public override string ToString() => $"{Transport}:{AddressA}:{PortA}-{AddressB}:{PortB}";
}

/// <summary>Process that owns a connection (A5). Null when unknown.</summary>
public sealed record ProcessRef(int ProcessId, string Name);

/// <summary>Base type of all events flowing from dissection/tracking to analyzers, quests and the UI.</summary>
public abstract record NetEvent
{
    public required NetEventKind Kind { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public Guid SessionId { get; init; }
    public ConnectionId? Connection { get; init; }
    public TrafficDirection Direction { get; init; }
    public ProcessRef? Process { get; init; }
    /// <summary>Numbers of the packets (within the session) that produced this event.</summary>
    public IReadOnlyList<long> PacketNumbers { get; init; } = Array.Empty<long>();
    /// <summary>Protocol ids of the packet's layers, outside → inside (e.g. eth, ipv4, tcp, tls).</summary>
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    /// <summary>Captured frame length in bytes.</summary>
    public int Length { get; init; }
    /// <summary>One-line English summary for logs/CLI; the UI builds its own text from the typed data.</summary>
    public string Summary { get; init; } = "";
    /// <summary>Monotonic number within the session (event order).</summary>
    public long Sequence { get; init; }
}

/// <summary>TCP segment events (B1, B9): flags, raw and relative seq/ack, states of both endpoints.</summary>
public sealed record TcpEvent : NetEvent
{
    public TcpFlags Flags { get; init; }
    public uint RawSeq { get; init; }
    public uint RawAck { get; init; }
    /// <summary>Sequence number relative to the sender's initial sequence number (Wireshark style); null before it is known.</summary>
    public long? RelativeSeq { get; init; }
    public long? RelativeAck { get; init; }
    public int PayloadLength { get; init; }
    /// <summary>Advertised receive window in bytes (window scaling applied when known).</summary>
    public long Window { get; init; }
    public TcpState ClientState { get; init; }
    public TcpState ServerState { get; init; }
    /// <summary>True when the sender is the client (the side that sent the SYN / opened the connection).</summary>
    public bool FromClient { get; init; }
    /// <summary>For duplicate ACKs: how many duplicates of this ACK have been seen (1, 2, 3 ...).</summary>
    public int DuplicateAckCount { get; init; }
}

/// <summary>Round-trip time sample from a segment and the ACK that covered it (B10).</summary>
public sealed record RttSampleEvent : NetEvent
{
    public TimeSpan Rtt { get; init; }
    public TimeSpan Min { get; init; }
    public TimeSpan Max { get; init; }
    public TimeSpan Average { get; init; }
    public int SampleCount { get; init; }
    /// <summary>"handshake" (SYN → SYN-ACK) or "data" (segment → ACK).</summary>
    public string Source { get; init; } = "data";
}

/// <summary>An application/network message: DNS, TLS, QUIC, HTTP, ARP, ICMP, DHCP ...</summary>
public sealed record MessageEvent : NetEvent
{
    public required IProtocolMessage Message { get; init; }
    /// <summary>For answers (DNS response, echo reply, HTTP response): time since the matching request.</summary>
    public TimeSpan? ResponseTime { get; init; }
    /// <summary>Packet number of the matching request, when matched.</summary>
    public long? RequestPacket { get; init; }
}

/// <summary>A UDP datagram that no application dissector claimed.</summary>
public sealed record UdpDatagramEvent : NetEvent
{
    public int PayloadLength { get; init; }
}
