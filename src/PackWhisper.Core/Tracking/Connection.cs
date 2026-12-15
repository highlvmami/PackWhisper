using System.Net;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Tracking;

/// <summary>
/// A TCP connection or UDP flow as the user sees it in the connection list.
/// "Client" is the side that opened it (sent the SYN, or the first datagram).
/// </summary>
public class Connection
{
    internal Connection(ConnectionId id, string transport, IPEndPoint client, IPEndPoint server, DateTimeOffset firstSeen)
    {
        Id = id;
        Transport = transport;
        Client = client;
        Server = server;
        FirstSeen = firstSeen;
        LastSeen = firstSeen;
    }

    public ConnectionId Id { get; }
    public string Key => Id.ToString();
    public string Transport { get; }
    public IPEndPoint Client { get; }
    public IPEndPoint Server { get; }
    public DateTimeOffset FirstSeen { get; }
    public DateTimeOffset LastSeen { get; internal set; }
    public long Packets { get; internal set; }
    public long BytesFromClient { get; internal set; }
    public long BytesFromServer { get; internal set; }
    /// <summary>Remote name from DNS (or TLS SNI). Null when unknown.</summary>
    public string? Domain { get; internal set; }
    /// <summary>Application protocols seen on this connection (dns, tls, http, quic ...).</summary>
    public SortedSet<string> Protocols { get; } = new(StringComparer.Ordinal);
    public string? TlsServerName { get; internal set; }
    public string? TlsVersion { get; internal set; }
    /// <summary>Cipher suite the server selected, as a name when known.</summary>
    public string? TlsCipher { get; internal set; }
    /// <summary>First certificate of the server chain, when it was sent in the clear.</summary>
    public TlsCertificateInfo? TlsCertificate { get; internal set; }
    public IReadOnlyList<string> Alpn { get; internal set; } = [];
    public string? QuicVersion { get; internal set; }
    public int HttpRequests { get; internal set; }

    /// <summary>Application that owns this connection on this computer (A5). Null when unknown.</summary>
    public ProcessRef? Process { get; internal set; }

    /// <summary>True once lookups gave up: the owner could not be found (short-lived socket, capture file ...).</summary>
    public bool ProcessUnknown { get; internal set; }

    public bool IsFromClient(IPAddress source, int port) => Client.Address.Equals(source) && Client.Port == port;
}

/// <summary>Running RTT statistics of a connection (B10).</summary>
public sealed class RttStats
{
    private readonly List<(DateTimeOffset At, TimeSpan Rtt)> _samples = new();

    public int Count { get; private set; }
    public TimeSpan Min { get; private set; } = TimeSpan.MaxValue;
    public TimeSpan Max { get; private set; }
    public TimeSpan Average => Count == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(_sumTicks / Count);
    private long _sumTicks;

    /// <summary>Samples for the RTT graph (capped so a long capture does not grow without bound).</summary>
    public IReadOnlyList<(DateTimeOffset At, TimeSpan Rtt)> Samples => _samples;

    internal void Add(DateTimeOffset at, TimeSpan rtt)
    {
        Count++;
        _sumTicks += rtt.Ticks;
        if (rtt < Min) Min = rtt;
        if (rtt > Max) Max = rtt;
        if (_samples.Count < 2000) _samples.Add((at, rtt));
    }
}
