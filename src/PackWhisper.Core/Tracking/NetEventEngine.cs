using System.Net;
using PackWhisper.Core.Packets;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Tracking;

/// <summary>
/// Turns decoded packets into <see cref="NetEvent"/>s ("what happened") and keeps the
/// connection table: TCP state machines (B1), TCP problems (B9), RTT samples (B10),
/// DNS query/answer matching and the IP → name map (B2), stream reassembly for TLS (B3)
/// and HTTP (B5), plus request/answer matching for ICMP echo (B7) and ARP (B6).
///
/// Not thread-safe for <see cref="Process"/>: a capture session feeds packets from one
/// thread. Snapshots (<see cref="Connections"/>) may be read from other threads.
/// </summary>
public sealed class NetEventEngine
{
    private const int StreamBufferLimit = 256 * 1024;

    private readonly Guid _sessionId;
    private readonly LocalAddressPolicy _local;
    private readonly IReadOnlyList<IStreamAnalyzer> _streamAnalyzers;
    private readonly Dictionary<ConnectionId, Connection> _connections = new();
    private readonly object _gate = new();
    private readonly Dictionary<(IPAddress Client, int Port, ushort Id), (DateTimeOffset At, long Packet, string? Name)> _dnsPending = new();
    private readonly Dictionary<(IPAddress From, IPAddress To, int Id, int Seq), (DateTimeOffset At, long Packet)> _echoPending = new();
    private readonly Dictionary<IPAddress, (DateTimeOffset At, long Packet)> _arpPending = new();
    private readonly IProcessResolver? _processes;
    private long _sequence;

    /// <summary>How long we keep retrying to find a connection's process before calling it "Unknown".</summary>
    private static readonly TimeSpan ProcessLookupWindow = TimeSpan.FromSeconds(5);

    /// <param name="processes">Maps local sockets to applications (A5); null for capture files.</param>
    public NetEventEngine(Guid sessionId, LocalAddressPolicy? local = null, IEnumerable<IStreamAnalyzer>? streamAnalyzers = null,
        IProcessResolver? processes = null)
    {
        _sessionId = sessionId;
        _processes = processes;
        _local = local ?? new LocalAddressPolicy();
        _streamAnalyzers = streamAnalyzers?.ToArray() ?? [];
    }

    public DnsNameMap Names { get; } = new();

    public IReadOnlyList<Connection> Connections
    {
        get
        {
            lock (_gate) return _connections.Values.ToList();
        }
    }

    public Connection? FindConnection(string key)
    {
        lock (_gate) return _connections.Values.FirstOrDefault(c => c.Key == key);
    }

    public IReadOnlyList<NetEvent> Process(PacketInfo packet)
    {
        var events = new List<NetEvent>(2);
        var facts = packet.Facts;
        var ctx = new EventContext(this, packet, events);

        if (facts.Transport == ProtocolIds.Tcp && facts.SourceAddress is not null && facts.DestinationAddress is not null)
        {
            lock (_gate) ProcessTcp(ctx);
        }
        else if (facts.Transport == ProtocolIds.Udp && facts.SourceAddress is not null && facts.DestinationAddress is not null)
        {
            lock (_gate) ProcessUdp(ctx);
        }

        // Messages from per-packet dissectors (DNS, ARP, ICMP, DHCP; QUIC is handled per flow above).
        foreach (var message in facts.Messages)
        {
            if (message is QuicPacketInfo) continue;
            ProcessMessage(ctx, message);
        }

        if (ctx.Connection is not null)
        {
            packet.Analysis.ConnectionKey = ctx.Connection.Key;
            packet.Analysis.Domain = ctx.Connection.Domain;
        }

        return events;
    }

    // ------------------------------------------------------------------ TCP

    private void ProcessTcp(EventContext ctx)
    {
        var f = ctx.Packet.Facts;
        var src = new IPEndPoint(f.SourceAddress!, f.SourcePort ?? 0);
        var dst = new IPEndPoint(f.DestinationAddress!, f.DestinationPort ?? 0);
        var flags = f.TcpFlags ?? TcpFlags.None;
        var seq = f.TcpSequenceNumber ?? 0;
        var ack = f.TcpAcknowledgmentNumber ?? 0;
        var len = f.PayloadLength ?? 0;
        var syn = flags.HasFlag(TcpFlags.Syn);
        var fin = flags.HasFlag(TcpFlags.Fin);
        var rst = flags.HasFlag(TcpFlags.Rst);
        var hasAck = flags.HasFlag(TcpFlags.Ack);
        var now = ctx.Packet.Timestamp;

        var id = NormalizedId(ProtocolIds.Tcp, src, dst);
        if (!_connections.TryGetValue(id, out var existing) || existing is not TcpConnection { } c || (c.Closed && syn && !hasAck))
        {
            // New connection (or a new one reusing the 4-tuple after the old one closed).
            var clientIsSource = syn ? !hasAck : GuessClientIsSource(src, dst);
            var midStream = !syn;
            c = new TcpConnection(id, clientIsSource ? src : dst, clientIsSource ? dst : src, now, midStream);
            c.Domain = Names.Lookup(c.Server.Address);
            _connections[id] = c;
        }

        ctx.Connection = c;
        ResolveProcess(c, now);
        var fromClient = c.IsFromClient(src.Address, src.Port);
        var s = fromClient ? c.ClientFlow : c.ServerFlow;   // sender
        var r = fromClient ? c.ServerFlow : c.ClientFlow;   // receiver
        Touch(c, now, fromClient, ctx.Packet.Raw.Data.Length);
        c.Domain ??= Names.Lookup(c.Server.Address);

        // --- sequence space initialisation
        if (syn)
        {
            s.HasBase = true;
            s.SawSyn = true;
            s.Base = seq;
            s.WindowScale = f.TcpWindowScale ?? -1;
        }
        else if (!s.HasBase)
        {
            s.HasBase = true;
            s.Base = seq - 1; // mid-stream: first byte we see becomes relative 1
        }

        var segLen = (uint)(len + (syn ? 1 : 0) + (fin ? 1 : 0));
        var notes = ctx.Packet.Analysis.Notes;
        NetEventKind? problem = null;

        // --- B9: retransmission / out-of-order (only for segments that occupy sequence space)
        if (segLen > 0 && s.HasNext && TcpConnection.Before(seq, s.NextSeq) && !rst)
        {
            var end = seq + segLen;
            var keepAlive = len <= 1 && !syn && !fin && seq == s.NextSeq - 1;
            if (keepAlive)
            {
                notes.Add("tcp.keepAlive");
            }
            else if (!s.SeenStarts.Contains(seq) && TakeFromGap(s, seq, end))
            {
                // Fills a hole we noticed earlier: these bytes were never seen, so they arrive late, not again.
                problem = NetEventKind.TcpOutOfOrder;
                c.OutOfOrder++;
                notes.Add("tcp.outOfOrder");
            }
            else
            {
                // Same bytes sent again. After ≥2 duplicate ACKs from the receiver for exactly this
                // sequence number it is a *fast* retransmission (Reno: 3 dup ACKs incl. the original).
                if (r.HasAck && r.LastAck == seq && r.DupAcks >= 2)
                {
                    problem = NetEventKind.TcpFastRetransmission;
                    c.FastRetransmissions++;
                    notes.Add("tcp.fastRetransmission");
                }
                else
                {
                    problem = NetEventKind.TcpRetransmission;
                    notes.Add("tcp.retransmission");
                }

                c.Retransmissions++;
                // Karn's algorithm: never take RTT samples from retransmitted data.
                foreach (var key in s.Unacked.Keys.Where(k => TcpConnection.Before(seq, k) && TcpConnection.BeforeOrEqual(k, end)).ToList())
                {
                    s.Unacked.Remove(key);
                }
            }
        }
        else if (segLen > 0 && s.HasNext && TcpConnection.Before(s.NextSeq, seq) && !syn)
        {
            notes.Add("tcp.lostSegment");
            if (s.Gaps.Count < 64) s.Gaps.Add((s.NextSeq, seq));
        }

        if (segLen > 0 && !rst)
        {
            // RTT candidates: first transmissions of data/FIN (the SYN's RTT is the handshake sample instead).
            if (problem is null && !syn && !notes.Contains("tcp.keepAlive")) s.Unacked[seq + segLen] = (now, ctx.Packet.Number);
            s.RememberStart(seq);
            if (!s.HasNext || TcpConnection.Before(s.NextSeq, seq + segLen))
            {
                s.NextSeq = seq + segLen;
                s.HasNext = true;
            }
        }

        // --- window (scaled once both sides offered window scaling, never on SYN segments)
        var rawWindow = f.TcpWindow ?? 0;
        var scale = c.ClientFlow.WindowScale >= 0 && c.ServerFlow.WindowScale >= 0 && !syn ? s.WindowScale : 0;
        long window = (long)rawWindow << Math.Max(0, scale);

        // --- ACK processing: RTT samples, duplicate ACKs, window updates
        NetEventKind? ackKind = null;
        var deferred = new List<NetEvent>();
        if (hasAck && !rst)
        {
            if (SampleRtt(ctx, c, r, ack) is { } rttEvent) deferred.Add(rttEvent);
            var pureAck = len == 0 && !syn && !fin;
            if (pureAck && s.HasAck && ack == s.LastAck && window == s.LastWindow && r.HasNext && TcpConnection.Before(ack, r.NextSeq))
            {
                s.DupAcks++;
                c.DuplicateAcks++;
                ackKind = NetEventKind.TcpDuplicateAck;
                notes.Add($"tcp.dupAck#{s.DupAcks}");
            }
            else if (pureAck && s.HasAck && ack == s.LastAck && window != s.LastWindow && s.LastWindow >= 0)
            {
                ackKind = NetEventKind.TcpWindowUpdate;
                notes.Add("tcp.windowUpdate");
            }
            else if (!s.HasAck || ack != s.LastAck)
            {
                s.DupAcks = 0;
            }

            s.HasAck = true;
            s.LastAck = ack;
            s.LastWindow = window;
        }

        if (rawWindow == 0 && !rst && !syn)
        {
            c.ZeroWindows++;
            notes.Add("tcp.zeroWindow");
        }

        // --- B1: state machine
        var wasClosed = c.Closed;
        var handshakeDone = false;
        if (rst)
        {
            c.ClientState = TcpState.Closed;
            c.ServerState = TcpState.Closed;
            c.WasReset = true;
            c.Closed = true;
        }
        else if (syn && !hasAck)
        {
            SetState(c, fromClient, TcpState.SynSent);
            SetState(c, !fromClient, TcpState.Listen);
            c.SynTime ??= now;
        }
        else if (syn && hasAck)
        {
            SetState(c, fromClient, TcpState.SynReceived);
            if (c.SynTime is { } t && c.HandshakeRtt is null)
            {
                c.HandshakeRtt = now - t;
                c.Rtt.Add(now, now - t);
                deferred.Add(new RttSampleEvent
                {
                    Kind = NetEventKind.RttSample, Rtt = now - t, Min = c.Rtt.Min, Max = c.Rtt.Max, Average = c.Rtt.Average,
                    SampleCount = c.Rtt.Count, Source = "handshake", Summary = $"Handshake RTT {(now - t).TotalMilliseconds:0.###} ms",
                });
            }
        }
        else
        {
            var me = fromClient ? c.ClientState : c.ServerState;
            var peer = fromClient ? c.ServerState : c.ClientState;
            if (hasAck && me == TcpState.SynSent && peer == TcpState.SynReceived)
            {
                SetState(c, fromClient, TcpState.Established);
                SetState(c, !fromClient, TcpState.Established);
                c.HandshakeComplete = true;
                handshakeDone = true;
            }

            // ACK of the peer's FIN moves the peer forward.
            if (hasAck && r.FinSent && ack == r.FinSeq + 1)
            {
                var peerState = fromClient ? c.ServerState : c.ClientState;
                SetState(c, !fromClient, peerState switch
                {
                    TcpState.FinWait1 => TcpState.FinWait2,
                    TcpState.Closing => TcpState.TimeWait,
                    TcpState.LastAck => TcpState.Closed,
                    _ => peerState,
                });
            }

            if (fin && r.FinSent && !(hasAck && ack == r.FinSeq + 1) && !s.FinSent)
            {
                // Simultaneous close: both sides sent FIN before seeing the other's (both FIN_WAIT_1 → CLOSING).
                s.FinSent = true;
                s.FinSeq = seq + (uint)len;
                SetState(c, true, TcpState.Closing);
                SetState(c, false, TcpState.Closing);
            }
            else if (fin)
            {
                s.FinSent = true;
                s.FinSeq = seq + (uint)len;
                var mine = fromClient ? c.ClientState : c.ServerState;
                SetState(c, fromClient, mine == TcpState.CloseWait ? TcpState.LastAck : TcpState.FinWait1);
                var theirs = fromClient ? c.ServerState : c.ClientState;
                SetState(c, !fromClient, theirs switch
                {
                    TcpState.FinWait1 => TcpState.Closing,     // simultaneous close
                    TcpState.FinWait2 => TcpState.TimeWait,
                    TcpState.LastAck or TcpState.Closed or TcpState.TimeWait => theirs,
                    _ => TcpState.CloseWait,
                });
            }

            if (c.ClientState is TcpState.Closed or TcpState.TimeWait && c.ServerState is TcpState.Closed or TcpState.TimeWait
                && (c.ClientFlow.FinSent || c.ServerFlow.FinSent))
            {
                c.Closed = true;
            }
        }

        // --- relative numbers and the packet-list one-liner
        long? relSeq = s.HasBase ? (uint)(seq - s.Base) : null;
        long? relAck = hasAck && r.HasBase ? (uint)(ack - r.Base) : null;
        ctx.Packet.Analysis.RelativeSeq = relSeq;
        ctx.Packet.Analysis.RelativeAck = relAck;
        ctx.Packet.Analysis.TcpSummary =
            $"{src.Port} → {dst.Port} [{TcpFlagsFormatter.Format(flags)}] Seq={relSeq}" + (hasAck ? $" Ack={relAck}" : "") + $" Win={window} Len={len}";

        // --- events
        var kind = rst ? NetEventKind.TcpReset
            : syn && !hasAck ? NetEventKind.TcpSyn
            : syn ? NetEventKind.TcpSynAck
            : fin ? NetEventKind.TcpFin
            : problem ?? (len > 0 ? NetEventKind.TcpData : ackKind ?? NetEventKind.TcpAck);
        Emit(ctx, new TcpEvent
        {
            Kind = kind, Flags = flags, RawSeq = seq, RawAck = ack, RelativeSeq = relSeq, RelativeAck = relAck, PayloadLength = len,
            Window = window, ClientState = c.ClientState, ServerState = c.ServerState, FromClient = fromClient,
            DuplicateAckCount = ackKind == NetEventKind.TcpDuplicateAck ? s.DupAcks : 0,
            Summary = ctx.Packet.Analysis.TcpSummary,
        });
        foreach (var extra in deferred) Emit(ctx, extra);
        if (problem is not null && kind != problem) Emit(ctx, TcpExtra(problem.Value, c, fromClient, flags, seq, ack, relSeq, relAck, len, window));
        if (ackKind is not null && kind != ackKind) Emit(ctx, TcpExtra(ackKind.Value, c, fromClient, flags, seq, ack, relSeq, relAck, len, window));
        if (rawWindow == 0 && !rst && !syn) Emit(ctx, TcpExtra(NetEventKind.TcpZeroWindow, c, fromClient, flags, seq, ack, relSeq, relAck, len, window));
        if (handshakeDone) Emit(ctx, TcpExtra(NetEventKind.TcpHandshakeComplete, c, fromClient, flags, seq, ack, relSeq, relAck, len, window));
        if (c.Closed && !wasClosed) Emit(ctx, TcpExtra(NetEventKind.TcpConnectionClosed, c, fromClient, flags, seq, ack, relSeq, relAck, len, window));

        // --- stream reassembly for TLS / HTTP
        if (len > 0 && !c.Stream.Disabled && problem is not NetEventKind.TcpRetransmission and not NetEventKind.TcpFastRetransmission)
        {
            var payload = ctx.Packet.Raw.Data.AsSpan(f.PayloadOffset ?? 0, Math.Min(len, ctx.Packet.Raw.Data.Length - (f.PayloadOffset ?? 0)));
            Reassemble(ctx, c, s, fromClient, syn ? seq + 1 : seq, payload);
        }
    }

    private static TcpEvent TcpExtra(NetEventKind kind, TcpConnection c, bool fromClient, TcpFlags flags, uint seq, uint ack,
        long? relSeq, long? relAck, int len, long window) => new()
    {
        Kind = kind, Flags = flags, RawSeq = seq, RawAck = ack, RelativeSeq = relSeq, RelativeAck = relAck, PayloadLength = len,
        Window = window, ClientState = c.ClientState, ServerState = c.ServerState, FromClient = fromClient,
        Summary = kind.ToString(),
    };

    private static void SetState(TcpConnection c, bool client, TcpState state)
    {
        if (client) c.ClientState = state;
        else c.ServerState = state;
    }

    /// <summary>B10: an ACK covering a segment we saw being sent gives one RTT sample (the newest covered segment).</summary>
    private static RttSampleEvent? SampleRtt(EventContext ctx, TcpConnection c, TcpConnection.Flow dataFlow, uint ack)
    {
        if (dataFlow.Unacked.Count == 0) return null;
        (DateTimeOffset At, long Packet)? newest = null;
        uint newestEnd = 0;
        foreach (var (end, sent) in dataFlow.Unacked.ToList())
        {
            if (!TcpConnection.BeforeOrEqual(end, ack)) continue;
            if (newest is null || TcpConnection.Before(newestEnd, end))
            {
                newest = sent;
                newestEnd = end;
            }

            dataFlow.Unacked.Remove(end);
        }

        if (newest is null) return null;
        var rtt = ctx.Packet.Timestamp - newest.Value.At;
        if (rtt < TimeSpan.Zero) return null;
        c.Rtt.Add(ctx.Packet.Timestamp, rtt);
        return new RttSampleEvent
        {
            Kind = NetEventKind.RttSample, Rtt = rtt, Min = c.Rtt.Min, Max = c.Rtt.Max, Average = c.Rtt.Average,
            SampleCount = c.Rtt.Count, Source = "data", PacketNumbers = [newest.Value.Packet, ctx.Packet.Number],
            Summary = $"RTT {rtt.TotalMilliseconds:0.###} ms",
        };
    }

    /// <summary>True when [seq, end) lies in a recorded hole; the hole shrinks accordingly.</summary>
    private static bool TakeFromGap(TcpConnection.Flow flow, uint seq, uint end)
    {
        for (var i = 0; i < flow.Gaps.Count; i++)
        {
            var (start, stop) = flow.Gaps[i];
            if (TcpConnection.BeforeOrEqual(start, seq) && TcpConnection.BeforeOrEqual(end, stop))
            {
                flow.Gaps.RemoveAt(i);
                if (TcpConnection.Before(start, seq)) flow.Gaps.Add((start, seq));
                if (TcpConnection.Before(end, stop)) flow.Gaps.Add((end, stop));
                return true;
            }
        }

        return false;
    }

    /// <summary>Delivers payload bytes in sequence order to the connection's stream parser.</summary>
    private void Reassemble(EventContext ctx, TcpConnection c, TcpConnection.Flow flow, bool fromClient, uint seq, ReadOnlySpan<byte> payload)
    {
        if (!flow.StreamHasExpected)
        {
            flow.StreamHasExpected = true;
            // With the SYN seen we know where the stream starts (ISN + 1), even if a later segment comes first.
            flow.StreamExpected = flow.SawSyn ? flow.Base + 1 : seq;
        }

        if (TcpConnection.Before(flow.StreamExpected, seq))
        {
            // Gap: keep it until the missing bytes arrive (bounded).
            if (flow.StreamPendingBytes + payload.Length > StreamBufferLimit)
            {
                c.Stream.Disabled = true;
                return;
            }

            flow.StreamPending[seq] = payload.ToArray();
            flow.StreamPendingBytes += payload.Length;
            return;
        }

        var skip = (int)(flow.StreamExpected - seq);
        if (skip >= payload.Length) return; // nothing new
        Deliver(ctx, c, fromClient, payload[skip..]);
        flow.StreamExpected = seq + (uint)payload.Length;

        while (flow.StreamPending.Count > 0)
        {
            var (nextSeq, bytes) = flow.StreamPending.First();
            if (TcpConnection.Before(flow.StreamExpected, nextSeq)) break;
            flow.StreamPending.Remove(nextSeq);
            flow.StreamPendingBytes -= bytes.Length;
            var overlap = (int)(flow.StreamExpected - nextSeq);
            if (overlap < bytes.Length)
            {
                Deliver(ctx, c, fromClient, bytes.AsSpan(overlap));
                flow.StreamExpected = nextSeq + (uint)bytes.Length;
            }
        }
    }

    private void Deliver(EventContext ctx, TcpConnection c, bool fromClient, ReadOnlySpan<byte> data)
    {
        var stream = c.Stream;
        if (stream.Disabled) return;
        if (stream.Parser is null)
        {
            if (!fromClient)
            {
                // Server spoke first (or client data not captured yet): wait a little.
                if (stream.ServerEarly.Count + data.Length > 64 * 1024) stream.Disabled = true;
                else stream.ServerEarly.AddRange(data.ToArray());
                return;
            }

            IStreamAnalyzer? analyzer = null;
            foreach (var candidate in _streamAnalyzers)
            {
                if (candidate.Accepts(data, c.Server.Port))
                {
                    analyzer = candidate;
                    break;
                }
            }

            if (analyzer is null)
            {
                stream.Disabled = true;
                stream.ServerEarly.Clear();
                return;
            }

            stream.Parser = analyzer.CreateParser();
            Publish(ctx, c, stream.Parser.Feed(true, data));
            if (stream.ServerEarly.Count > 0)
            {
                Publish(ctx, c, stream.Parser.Feed(false, stream.ServerEarly.ToArray()));
                stream.ServerEarly.Clear();
            }
        }
        else
        {
            Publish(ctx, c, stream.Parser.Feed(fromClient, data));
        }

        if (stream.Parser?.Done == true) stream.Disabled = true;
    }

    private void Publish(EventContext ctx, TcpConnection c, IReadOnlyList<IProtocolMessage> messages)
    {
        foreach (var message in messages) ProcessMessage(ctx, message);
    }

    private bool GuessClientIsSource(IPEndPoint src, IPEndPoint dst)
    {
        // Mid-stream: the well-known (low) port is usually the server's.
        if (src.Port >= 1024 && dst.Port < 1024) return true;
        if (dst.Port >= 1024 && src.Port < 1024) return false;
        var srcLocal = _local.IsLocal(src.Address);
        var dstLocal = _local.IsLocal(dst.Address);
        if (srcLocal != dstLocal) return srcLocal;
        return src.Port > dst.Port;
    }

    // ------------------------------------------------------------------ UDP

    private void ProcessUdp(EventContext ctx)
    {
        var f = ctx.Packet.Facts;
        var src = new IPEndPoint(f.SourceAddress!, f.SourcePort ?? 0);
        var dst = new IPEndPoint(f.DestinationAddress!, f.DestinationPort ?? 0);
        var id = NormalizedId(ProtocolIds.Udp, src, dst);
        if (!_connections.TryGetValue(id, out var c))
        {
            var clientIsSource = !(src.Port < 1024 && dst.Port >= 1024) && (dst.Port < 1024 || src.Port >= dst.Port || _local.IsLocal(src.Address));
            c = new Connection(id, ProtocolIds.Udp, clientIsSource ? src : dst, clientIsSource ? dst : src, ctx.Packet.Timestamp)
            {
                Domain = null,
            };
            c.Domain = Names.Lookup(c.Server.Address);
            _connections[id] = c;
        }

        ctx.Connection = c;
        ResolveProcess(c, ctx.Packet.Timestamp);
        var fromClient = c.IsFromClient(src.Address, src.Port);
        Touch(c, ctx.Packet.Timestamp, fromClient, ctx.Packet.Raw.Data.Length);
        c.Domain ??= Names.Lookup(c.Server.Address);

        var quic = f.Messages.OfType<QuicPacketInfo>().FirstOrDefault();
        if (quic is not null)
        {
            // B4: one QuicDetected per flow (the first packet with a version, usually the Initial).
            var first = !c.Protocols.Contains(ProtocolIds.Quic);
            c.Protocols.Add(ProtocolIds.Quic);
            if (quic.Version is not null && c.QuicVersion is null)
            {
                c.QuicVersion = quic.Version;
                Emit(ctx, new MessageEvent { Kind = NetEventKind.QuicDetected, Message = quic, Summary = $"QUIC {quic.Version}" });
            }
            else if (first && quic.Version is null)
            {
                Emit(ctx, new MessageEvent { Kind = NetEventKind.QuicDetected, Message = quic, Summary = "QUIC (short header)" });
            }
        }
        else if (f.Messages.Count == 0)
        {
            Emit(ctx, new UdpDatagramEvent
            {
                Kind = NetEventKind.UdpDatagram, PayloadLength = f.PayloadLength ?? 0,
                Summary = $"{src} → {dst} Len={f.PayloadLength}",
            });
        }
    }

    // ------------------------------------------------------------------ messages

    private void ProcessMessage(EventContext ctx, IProtocolMessage message)
    {
        var f = ctx.Packet.Facts;
        TimeSpan? responseTime = null;
        long? requestPacket = null;
        var now = ctx.Packet.Timestamp;
        var summary = message.Kind.ToString();
        switch (message)
        {
            case DnsMessage dns when f.SourceAddress is not null && f.DestinationAddress is not null:
                ctx.Connection?.Protocols.Add(ProtocolIds.Dns);
                if (!dns.IsResponse)
                {
                    _dnsPending[(f.SourceAddress, f.SourcePort ?? 0, dns.TransactionId)] = (now, ctx.Packet.Number, dns.QueryName);
                    summary = $"DNS query {dns.QueryName}";
                }
                else
                {
                    var key = (f.DestinationAddress, f.DestinationPort ?? 0, dns.TransactionId);
                    if (_dnsPending.Remove(key, out var query))
                    {
                        responseTime = now - query.At;
                        requestPacket = query.Packet;
                    }

                    var asked = dns.QueryName ?? "";
                    foreach (var answer in dns.Answers)
                    {
                        if (answer.Address is { } ip) Names.Learn(ip, asked.Length > 0 ? asked : answer.Name, now, TimeSpan.FromSeconds(answer.Ttl));
                    }

                    summary = $"DNS response {dns.ResponseCodeName} {asked}";
                }

                break;
            case TlsHello hello:
                if (ctx.Connection is { } tc)
                {
                    tc.Protocols.Add(ProtocolIds.Tls);
                    if (hello.IsClientHello)
                    {
                        tc.TlsServerName = hello.ServerName;
                        if (hello.ServerName is { Length: > 0 } sni)
                        {
                            Names.Learn(tc.Server.Address, sni, now, TimeSpan.Zero, "sni");
                            tc.Domain ??= sni;
                        }
                    }
                    else
                    {
                        tc.TlsVersion = hello.Version;
                        if (hello.CipherSuites.Count > 0) tc.TlsCipher = hello.CipherSuites[0];
                        if (hello.Alpn.Count > 0) tc.Alpn = hello.Alpn;
                    }
                }

                summary = hello.IsClientHello ? $"TLS ClientHello SNI={hello.ServerName}" : $"TLS ServerHello {hello.Version}";
                break;
            case TlsCertificateInfo certificate:
                if (ctx.Connection is { } cc) cc.TlsCertificate = certificate;
                summary = $"TLS certificate {certificate.Subject}";
                break;
            case HttpMessage http:
                if (ctx.Connection is { } hc)
                {
                    hc.Protocols.Add(ProtocolIds.Http);
                    if (http.IsRequest)
                    {
                        hc.HttpRequests++;
                        if (http.Header("Host") is { Length: > 0 } host) hc.Domain ??= host.Split(':')[0];
                    }
                }

                summary = http.IsRequest ? $"HTTP {http.Method} {http.Target}" : $"HTTP {http.StatusCode} {http.Reason}";
                break;
            case IcmpMessage icmp when f.SourceAddress is not null && f.DestinationAddress is not null:
                if (icmp.Identifier is { } ident && icmp.SequenceNumber is { } sq)
                {
                    if (icmp.Kind == NetEventKind.IcmpEchoRequest)
                    {
                        _echoPending[(f.SourceAddress, f.DestinationAddress, ident, sq)] = (now, ctx.Packet.Number);
                    }
                    else if (icmp.Kind == NetEventKind.IcmpEchoReply && _echoPending.Remove((f.DestinationAddress, f.SourceAddress, ident, sq), out var req))
                    {
                        responseTime = now - req.At;
                        requestPacket = req.Packet;
                    }
                }

                summary = $"{icmp.TypeName}";
                break;
            case ArpMessage arp:
                if (arp.Kind == NetEventKind.ArpRequest) _arpPending[arp.TargetIp] = (now, ctx.Packet.Number);
                else if (_arpPending.Remove(arp.SenderIp, out var areq))
                {
                    responseTime = now - areq.At;
                    requestPacket = areq.Packet;
                }

                summary = arp.Kind == NetEventKind.ArpRequest ? $"Who has {arp.TargetIp}?" : $"{arp.SenderIp} is at {arp.SenderMac}";
                break;
            case DhcpMessage dhcp:
                ctx.Connection?.Protocols.Add(ProtocolIds.Dhcp);
                summary = $"DHCP {dhcp.MessageTypeName}";
                break;
        }

        Emit(ctx, new MessageEvent
        {
            Kind = message.Kind, Message = message, ResponseTime = responseTime, RequestPacket = requestPacket, Summary = summary,
        });
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// A5: asks the resolver which application owns our end of the connection. The socket
    /// table is polled, so the first packets of a new connection may arrive before the table
    /// knows it; we retry on later packets for a few seconds, then mark it "Unknown".
    /// </summary>
    private void ResolveProcess(Connection c, DateTimeOffset now)
    {
        if (c.Process is not null || c.ProcessUnknown) return;
        if (_processes is null)
        {
            c.ProcessUnknown = true;
            return;
        }

        var local = _local.IsLocal(c.Client.Address) ? c.Client : _local.IsLocal(c.Server.Address) ? c.Server : null;
        c.Process = local is null ? null : _processes.Resolve(c.Transport, local);
        if (c.Process is null && (local is null || now - c.FirstSeen > ProcessLookupWindow)) c.ProcessUnknown = true;
    }

    private static void Touch(Connection c, DateTimeOffset now, bool fromClient, int bytes)
    {
        c.LastSeen = now;
        c.Packets++;
        if (fromClient) c.BytesFromClient += bytes;
        else c.BytesFromServer += bytes;
    }

    /// <summary>Both directions of a conversation map to the same id: the smaller endpoint comes first.</summary>
    public static ConnectionId NormalizedId(string transport, IPEndPoint a, IPEndPoint b)
    {
        var cmp = CompareEndpoints(a, b);
        return cmp <= 0
            ? new ConnectionId(transport, a.Address, a.Port, b.Address, b.Port)
            : new ConnectionId(transport, b.Address, b.Port, a.Address, a.Port);
    }

    private static int CompareEndpoints(IPEndPoint a, IPEndPoint b)
    {
        var ab = a.Address.GetAddressBytes();
        var bb = b.Address.GetAddressBytes();
        if (ab.Length != bb.Length) return ab.Length.CompareTo(bb.Length);
        for (var i = 0; i < ab.Length; i++)
        {
            if (ab[i] != bb[i]) return ab[i].CompareTo(bb[i]);
        }

        return a.Port.CompareTo(b.Port);
    }

    private readonly Dictionary<string, string[]> _chains = new();

    /// <summary>One shared array per layer chain (eth, ipv4, tcp ...): a capture has only a handful of them.</summary>
    private string[] SharedChain(IReadOnlyList<ProtocolLayer> layers)
    {
        var key = string.Join('/', layers.Select(l => l.ProtocolId));
        if (!_chains.TryGetValue(key, out var chain))
        {
            chain = layers.Select(l => l.ProtocolId).ToArray();
            if (_chains.Count < 500) _chains[key] = chain;
        }

        return chain;
    }

    private void Emit(EventContext ctx, NetEvent e)
    {
        var f = ctx.Packet.Facts;
        var completed = e with
        {
            SessionId = _sessionId,
            Timestamp = ctx.Packet.Timestamp,
            Connection = ctx.Connection?.Id,
            Process = ctx.Connection?.Process,
            Direction = _local.Direction(f.SourceAddress, f.DestinationAddress),
            PacketNumbers = e.PacketNumbers.Count > 0 ? e.PacketNumbers : [ctx.Packet.Number],
            Layers = SharedChain(ctx.Packet.Layers),
            Length = ctx.Packet.Raw.Data.Length,
            Sequence = ++_sequence,
        };
        ctx.Events.Add(completed);
    }

    private sealed class EventContext(NetEventEngine engine, PacketInfo packet, List<NetEvent> events)
    {
        public NetEventEngine Engine { get; } = engine;
        public PacketInfo Packet { get; } = packet;
        public List<NetEvent> Events { get; } = events;
        public Connection? Connection { get; set; }
    }
}
