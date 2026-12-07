using System.Net;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Tracking;

/// <summary>
/// TCP connection tracking (B1, B9, B10). PackWhisper sits on one host and sees both
/// directions, so it infers each endpoint's state machine (RFC 793) from the segments:
///
///   client                      server
///   SYN_SENT    ── SYN ──▶      (LISTEN)
///               ◀─ SYN+ACK ──   SYN_RECEIVED
///   ESTABLISHED ── ACK ──▶      ESTABLISHED          three-way handshake
///   FIN_WAIT_1  ── FIN ──▶      CLOSE_WAIT
///   FIN_WAIT_2  ◀─ ACK ──
///   TIME_WAIT   ◀─ FIN ──       LAST_ACK
///               ── ACK ──▶      CLOSED               four-way close
///
/// Sequence numbers are shown relative to each side's initial sequence number (ISN),
/// so the first data byte is 1 — like the textbook figures.
/// </summary>
public sealed class TcpConnection : Connection
{
    internal TcpConnection(ConnectionId id, IPEndPoint client, IPEndPoint server, DateTimeOffset firstSeen, bool midStream)
        : base(id, ProtocolIds.Tcp, client, server, firstSeen)
    {
        JoinedMidStream = midStream;
        if (midStream)
        {
            // Capture started after the handshake: we only know the connection is open.
            ClientState = TcpState.Established;
            ServerState = TcpState.Established;
        }
    }

    public TcpState ClientState { get; internal set; } = TcpState.Closed;
    public TcpState ServerState { get; internal set; } = TcpState.Closed;
    /// <summary>The capture started in the middle of this connection (no SYN seen).</summary>
    public bool JoinedMidStream { get; }
    public bool HandshakeComplete { get; internal set; }
    public bool Closed { get; internal set; }
    public bool WasReset { get; internal set; }
    public int Retransmissions { get; internal set; }
    public int FastRetransmissions { get; internal set; }
    public int DuplicateAcks { get; internal set; }
    public int OutOfOrder { get; internal set; }
    public int ZeroWindows { get; internal set; }
    public RttStats Rtt { get; } = new();
    /// <summary>Time from SYN to SYN-ACK: the handshake RTT.</summary>
    public TimeSpan? HandshakeRtt { get; internal set; }

    internal Flow ClientFlow { get; } = new();
    internal Flow ServerFlow { get; } = new();
    internal StreamState Stream { get; } = new();
    internal DateTimeOffset? SynTime { get; set; }

    /// <summary>Per-direction sequence space bookkeeping.</summary>
    internal sealed class Flow
    {
        public bool HasBase;
        public bool SawSyn;
        public uint Base;
        // Holes in the sequence space ("previous segment not captured"); a later segment inside one is out-of-order.
        public readonly List<(uint Start, uint End)> Gaps = new();
        public bool HasNext;
        public uint NextSeq;          // highest seq + segment length seen
        public bool HasAck;
        public uint LastAck;
        public long LastWindow = -1;
        public int DupAcks;
        public int WindowScale = -1;  // from this side's SYN; -1 = not offered
        public bool FinSent;
        public uint FinSeq;
        public readonly Queue<uint> RecentStarts = new();
        public readonly HashSet<uint> SeenStarts = new();
        // RTT: end sequence number → (time sent, packet number); removed when acked or retransmitted (Karn).
        public readonly Dictionary<uint, (DateTimeOffset At, long Packet)> Unacked = new();
        public bool StreamHasExpected;
        public uint StreamExpected;
        public readonly SortedDictionary<uint, byte[]> StreamPending = new(SerialComparer.Instance);
        public int StreamPendingBytes;

        public void RememberStart(uint seq)
        {
            if (!SeenStarts.Add(seq)) return;
            RecentStarts.Enqueue(seq);
            if (RecentStarts.Count > 4096) SeenStarts.Remove(RecentStarts.Dequeue());
        }
    }

    internal sealed class StreamState
    {
        public IStreamParser? Parser;
        public bool Disabled;
        public readonly List<byte> ServerEarly = new();
    }

    /// <summary>Serial number arithmetic (RFC 1982): a precedes b when (int)(a - b) &lt; 0.</summary>
    internal static bool Before(uint a, uint b) => (int)(a - b) < 0;
    internal static bool BeforeOrEqual(uint a, uint b) => (int)(a - b) <= 0;

    internal sealed class SerialComparer : IComparer<uint>
    {
        public static readonly SerialComparer Instance = new();
        public int Compare(uint x, uint y) => x == y ? 0 : Before(x, y) ? -1 : 1;
    }
}
