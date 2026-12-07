using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Api;

/// <summary>Connections, NetEvents and the IP → name map of the current session (stage 3).</summary>
public static class TrackingEndpoints
{
    public static void MapTrackingApi(this RouteGroupBuilder api)
    {
        api.MapGet("/connections", (SessionManager s) =>
            Results.Ok(s.Current?.Tracker?.Connections.OrderBy(c => c.FirstSeen).Select(ConnectionDto.From).ToArray()
                       ?? Array.Empty<ConnectionDto>()));

        api.MapGet("/connections/{key}", (SessionManager s, string key) =>
            s.Current?.Tracker?.FindConnection(key) is { } c ? Results.Ok(ConnectionDetailDto.From(c)) : Results.NotFound(new ApiError("errors.notFound")));

        // ?from=0&count=500&kind=DnsResponse&connection=tcp:...
        api.MapGet("/events", (SessionManager s, int? from, int? count, string? kind, string? connection) =>
        {
            var session = s.Current;
            if (session is null) return Results.Ok(Array.Empty<EventDto>());
            NetEventKind? k = Enum.TryParse<NetEventKind>(kind, ignoreCase: true, out var parsed) ? parsed : null;
            Func<NetEvent, bool>? filter = k is null && connection is null
                ? null
                : e => (k is null || e.Kind == k) && (connection is null || e.Connection?.ToString() == connection);
            var events = session.Events.Query(from ?? 0, count ?? 500, filter);
            return Results.Ok(events.Select(EventDto.From).ToArray());
        });

        api.MapGet("/names", (SessionManager s) =>
            Results.Ok(s.Current?.Tracker?.Names.Snapshot()
                .Select(p => new { address = p.Key.ToString(), name = p.Value.Name, source = p.Value.Source, ttl = p.Value.Ttl.TotalSeconds })
                .OrderBy(x => x.name)
                .ToArray() ?? []));
    }
}

public sealed record EndpointDto(string Address, int Port);

public record ConnectionDto(
    string Key,
    string Transport,
    EndpointDto Client,
    EndpointDto Server,
    string? Domain,
    double FirstSeen,
    double LastSeen,
    long Packets,
    long BytesFromClient,
    long BytesFromServer,
    IReadOnlyList<string> Protocols,
    string? ClientState,
    string? ServerState,
    bool? MidStream,
    bool? Closed,
    bool? Reset,
    int? Retransmissions,
    int? DuplicateAcks,
    double? RttAverageMs,
    string? TlsServerName,
    string? TlsVersion,
    string? QuicVersion,
    string? App = null,
    int? AppPid = null,
    bool AppUnknown = false)
{
    public static ConnectionDto From(Connection c)
    {
        var tcp = c as TcpConnection;
        return new ConnectionDto(c.Key, c.Transport,
            new EndpointDto(c.Client.Address.ToString(), c.Client.Port), new EndpointDto(c.Server.Address.ToString(), c.Server.Port),
            c.Domain, c.FirstSeen.ToUnixTimeMilliseconds(), c.LastSeen.ToUnixTimeMilliseconds(), c.Packets, c.BytesFromClient, c.BytesFromServer,
            c.Protocols.ToArray(), tcp?.ClientState.ToString(), tcp?.ServerState.ToString(), tcp?.JoinedMidStream, tcp?.Closed, tcp?.WasReset,
            tcp?.Retransmissions, tcp?.DuplicateAcks, tcp is { Rtt.Count: > 0 } ? tcp.Rtt.Average.TotalMilliseconds : null,
            c.TlsServerName, c.TlsVersion, c.QuicVersion, c.Process?.Name, c.Process?.ProcessId, c.Process is null && c.ProcessUnknown);
    }
}

/// <summary>Connection plus RTT details (B10) for the detail panel and later graphs.</summary>
public sealed record ConnectionDetailDto(ConnectionDto Connection, object? Tcp)
{
    public static ConnectionDetailDto From(Connection c) => new(ConnectionDto.From(c), c is TcpConnection t
        ? new
        {
            handshakeComplete = t.HandshakeComplete,
            handshakeRttMs = t.HandshakeRtt?.TotalMilliseconds,
            rtt = new
            {
                count = t.Rtt.Count,
                minMs = t.Rtt.Count > 0 ? t.Rtt.Min.TotalMilliseconds : (double?)null,
                maxMs = t.Rtt.Count > 0 ? t.Rtt.Max.TotalMilliseconds : (double?)null,
                avgMs = t.Rtt.Count > 0 ? t.Rtt.Average.TotalMilliseconds : (double?)null,
                samples = t.Rtt.Samples.Select(x => new { t = x.At.ToUnixTimeMilliseconds(), ms = x.Rtt.TotalMilliseconds }),
            },
            retransmissions = t.Retransmissions,
            fastRetransmissions = t.FastRetransmissions,
            duplicateAcks = t.DuplicateAcks,
            outOfOrder = t.OutOfOrder,
            zeroWindows = t.ZeroWindows,
            alpn = t.Alpn,
            httpRequests = t.HttpRequests,
        }
        : null);
}

/// <summary>
/// NetEvent for the UI. <see cref="Details"/> is typed as object so the JSON serializer writes
/// the runtime type's properties (TCP numbers, the DNS message, the TLS hello ...).
/// </summary>
public sealed record EventDto(
    long Seq,
    string Kind,
    double T,
    string? Connection,
    string Direction,
    IReadOnlyList<long> Packets,
    string Summary,
    object? Details)
{
    public static EventDto From(NetEvent e) => new(
        e.Sequence,
        e.Kind.ToString(),
        e.Timestamp.ToUnixTimeMilliseconds() + e.Timestamp.Ticks % TimeSpan.TicksPerMillisecond / 10_000.0,
        e.Connection?.ToString(),
        e.Direction.ToString().ToLowerInvariant(),
        e.PacketNumbers,
        e.Summary,
        e switch
        {
            TcpEvent t => new
            {
                flags = TcpFlagsFormatter.Names(t.Flags),
                t.RawSeq, t.RawAck, t.RelativeSeq, t.RelativeAck, t.PayloadLength, t.Window,
                clientState = t.ClientState.ToString(), serverState = t.ServerState.ToString(), t.FromClient, t.DuplicateAckCount,
            },
            RttSampleEvent r => new
            {
                rttMs = r.Rtt.TotalMilliseconds, minMs = r.Min.TotalMilliseconds, maxMs = r.Max.TotalMilliseconds,
                avgMs = r.Average.TotalMilliseconds, r.SampleCount, r.Source,
            },
            MessageEvent m => new { message = (object)m.Message, responseTimeMs = m.ResponseTime?.TotalMilliseconds, m.RequestPacket },
            UdpDatagramEvent u => new { u.PayloadLength },
            _ => null,
        });
}
