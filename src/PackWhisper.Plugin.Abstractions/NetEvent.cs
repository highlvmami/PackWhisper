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
    TlsClientHello, TlsServerHello, QuicDetected,
    HttpRequest, HttpResponse,
    ArpRequest, ArpReply,
    IcmpEchoRequest, IcmpEchoReply, IcmpTimeExceeded,
    DhcpDiscover, DhcpOffer, DhcpRequest, DhcpAck,
    UdpDatagram, RttSample, SuspiciousActivity,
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
    public required DateTimeOffset Timestamp { get; init; }
    public required Guid SessionId { get; init; }
    public ConnectionId? Connection { get; init; }
    public TrafficDirection Direction { get; init; }
    public ProcessRef? Process { get; init; }
    /// <summary>Numbers of the packets (within the session) that produced this event.</summary>
    public IReadOnlyList<long> PacketNumbers { get; init; } = Array.Empty<long>();
}
