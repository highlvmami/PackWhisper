namespace PackWhisper.Simulation;

public enum ArqProtocol { StopAndWait, GoBackN, SelectiveRepeat }

/// <param name="Segments">Packets to deliver.</param>
/// <param name="WindowSize">Window N (Stop-and-wait always uses 1).</param>
/// <param name="RttMs">Round trip of the channel without transmission times.</param>
/// <param name="TxMs">Time the sender needs to put one packet on the wire (packets leave TxMs apart).</param>
/// <param name="LossRate">Chance that a data packet, and independently an ACK, is lost.</param>
/// <param name="TimeoutMs">Retransmission timer; 0 picks 1.5 × RTT. A value below the RTT shows premature timeouts.</param>
public sealed record ArqParams(
    int Segments = 12,
    int WindowSize = 4,
    double RttMs = 100,
    double TxMs = 10,
    double LossRate = 0.2,
    double TimeoutMs = 0,
    ulong Seed = 1)
{
    public ArqParams Normalize() => this with
    {
        Segments = Math.Clamp(Segments, 1, 500),
        WindowSize = Math.Clamp(WindowSize, 1, 64),
        RttMs = Math.Clamp(double.IsFinite(RttMs) ? RttMs : 100, 1, 5000),
        TxMs = Math.Clamp(double.IsFinite(TxMs) ? TxMs : 10, 0.1, 1000),
        LossRate = Math.Clamp(double.IsFinite(LossRate) ? LossRate : 0, 0, 0.9),
        TimeoutMs = Math.Clamp(double.IsFinite(TimeoutMs) ? TimeoutMs : 0, 0, 60_000),
        Seed = Seed & Prng.SafeSeedMask,
    };

    public double EffectiveTimeoutMs => TimeoutMs > 0 ? TimeoutMs : 1.5 * RttMs;
}

/// <summary>One packet on the wire, for the time-sequence diagram.</summary>
/// <param name="IsAck">Data packet or acknowledgement.</param>
/// <param name="Label">What is printed on the arrow, e.g. "pkt3" / "ACK 2"; Stop-and-wait shows the alternating bit.</param>
/// <param name="ArriveMs">Null when the packet was lost.</param>
/// <param name="Outcome">Data: delivered, buffered, discarded, duplicate, lost. ACK: used, stale, lost.</param>
public sealed record ArqPacket(bool IsAck, int Seq, string Label, double SentMs, double? ArriveMs, bool Retransmission, string Outcome);

public sealed record ArqEvent(double TimeMs, string Side, string Kind, int Seq, bool Important, string Key, IReadOnlyDictionary<string, string> Args);

public sealed record ArqStats(
    double DurationMs, long Transmissions, int Retransmissions, int UnnecessaryRetransmissions, int DataLost, int AckLost, int Timeouts, double Efficiency, bool Completed);

public sealed record ArqResult(ArqProtocol Protocol, ArqParams Params, IReadOnlyList<ArqPacket> Packets, IReadOnlyList<ArqEvent> Events, ArqStats Stats);

/// <summary>
/// D3/D4 — reliable data transfer over a lossy channel (Kurose &amp; Ross §3.4).
/// Sequence numbers are not wrapped around (no modulo): the diagram shows plain packet numbers, and the
/// "window size ≤ half the sequence space" issue of Selective Repeat is a separate topic.
/// Same seed ⇒ same loss pattern for the same packet and transmission attempt, whatever the protocol.
/// </summary>
public static class ArqSimulator
{
    public static IReadOnlyList<ArqResult> Compare(ArqParams p) =>
        [Run(p, ArqProtocol.GoBackN), Run(p, ArqProtocol.SelectiveRepeat)];

    public static ArqResult Run(ArqParams requested, ArqProtocol protocol)
    {
        var p = requested.Normalize();
        if (protocol == ArqProtocol.StopAndWait) p = p with { WindowSize = 1 };
        var s = new Session(p, protocol);
        s.Execute();
        return s.Result();
    }

    private enum Kind { Data, Ack, Timeout }

    private sealed class Session
    {
        private readonly ArqParams _p;
        private readonly ArqProtocol _proto;
        private readonly PriorityQueue<(Kind Kind, int Value, int Gen, int PacketIndex), (double Time, long Order)> _queue = new();
        private long _order;
        private double _now;
        private double _senderFree;

        private int _base, _next;
        private readonly bool[] _acked;
        private readonly int[] _dataAttempts;
        private readonly Dictionary<int, int> _ackAttempts = new();
        private readonly int[] _timerGen;
        private int _gbnGen;
        private bool _gbnTimerRunning;

        private int _rcvBase;
        private readonly bool[] _received;
        private readonly bool[] _delivered;

        private readonly List<ArqPacket> _packets = new();
        private readonly List<ArqEvent> _events = new();
        private long _transmissions;
        private int _retrans, _unnecessary, _dataLost, _ackLost, _timeouts;
        private double _doneAt = -1;

        public Session(ArqParams p, ArqProtocol proto)
        {
            _p = p;
            _proto = proto;
            _acked = new bool[p.Segments];
            _dataAttempts = new int[p.Segments];
            _timerGen = new int[p.Segments];
            _received = new bool[p.Segments];
            _delivered = new bool[p.Segments];
        }

        public void Execute()
        {
            Emit("sender", "start", 0, true, "sim.arq.start", ("protocol", _proto.ToString()), ("window", _p.WindowSize.ToString()));
            FillWindow();
            var steps = 0;
            while (_queue.TryDequeue(out var ev, out var key) && _doneAt < 0 && steps++ < 2_000_000)
            {
                _now = key.Time;
                if (_now > 3_600_000) break;
                switch (ev.Kind)
                {
                    case Kind.Data: OnData(ev.PacketIndex); break;
                    case Kind.Ack: OnAck(ev.PacketIndex); break;
                    case Kind.Timeout: OnTimeout(ev.Value, ev.Gen); break;
                }
            }
        }

        public ArqResult Result()
        {
            var done = _doneAt >= 0;
            var duration = done ? _doneAt : _now;
            var stats = new ArqStats(duration, _transmissions, _retrans, _unnecessary, _dataLost, _ackLost, _timeouts,
                _transmissions == 0 ? 0 : (double)_p.Segments / _transmissions, done);
            return new ArqResult(_proto, _p, _packets, _events, stats);
        }

        private string Label(int seq) => _proto == ArqProtocol.StopAndWait ? $"pkt{seq} (bit {seq % 2})" : $"pkt{seq}";
        private string AckLabel(int n) => _proto == ArqProtocol.StopAndWait ? $"ACK {n} (bit {n % 2})" : $"ACK {n}";

        private void Schedule(double time, Kind kind, int value, int gen = 0, int packet = -1) =>
            _queue.Enqueue((kind, value, gen, packet), (time, _order++));

        private void Emit(string side, string kind, int seq, bool important, string key, params (string, string)[] args) =>
            _events.Add(new ArqEvent(Math.Round(_now, 3), side, kind, seq, important, key, args.ToDictionary(a => a.Item1, a => a.Item2)));

        // ----- sender -----

        private void FillWindow()
        {
            while (_next < _p.Segments && _next < _base + _p.WindowSize) SendData(_next++, false);
        }

        private void SendData(int seq, bool retransmit)
        {
            _dataAttempts[seq]++;
            _transmissions++;
            var start = Math.Max(_now, _senderFree);
            _senderFree = start + _p.TxMs;
            if (retransmit)
            {
                _retrans++;
                if (_received[seq]) _unnecessary++;
            }
            var lost = Prng.Lost(_p.Seed, 10, (ulong)seq, (ulong)_dataAttempts[seq], _p.LossRate);
            var arrive = start + _p.TxMs + _p.RttMs / 2;
            var index = _packets.Count;
            _packets.Add(new ArqPacket(false, seq, Label(seq), Math.Round(start, 3), lost ? null : Math.Round(arrive, 3), retransmit, lost ? "lost" : "pending"));
            var prev = _now;
            _now = start;
            Emit("sender", retransmit ? "retransmit" : "send", seq, retransmit, retransmit ? "sim.arq.retransmit" : "sim.arq.send", ("seq", seq.ToString()), ("label", Label(seq)));
            if (lost)
            {
                _dataLost++;
                Emit("channel", "dataLost", seq, true, "sim.arq.dataLost", ("seq", seq.ToString()));
            }
            _now = prev;
            if (!lost) Schedule(arrive, Kind.Data, seq, 0, index);
            StartTimerFor(seq, start);
        }

        private void StartTimerFor(int seq, double at)
        {
            if (_proto == ArqProtocol.GoBackN)
            {
                // One timer, for the oldest unacknowledged packet.
                if (!_gbnTimerRunning || seq == _base && _dataAttempts[seq] > 1)
                {
                    _gbnTimerRunning = true;
                    _gbnGen++;
                    Schedule(at + _p.EffectiveTimeoutMs, Kind.Timeout, _base, _gbnGen);
                }
            }
            else
            {
                _timerGen[seq]++;
                Schedule(at + _p.EffectiveTimeoutMs, Kind.Timeout, seq, _timerGen[seq]);
            }
        }

        private void OnTimeout(int seq, int gen)
        {
            if (_proto == ArqProtocol.GoBackN)
            {
                if (gen != _gbnGen || !_gbnTimerRunning || _base >= _p.Segments) return;
                _timeouts++;
                Emit("sender", "timeout", _base, true, "sim.arq.timeoutGbn", ("seq", _base.ToString()), ("last", (_next - 1).ToString()));
                _gbnTimerRunning = false;
                var from = _base;
                var to = _next;
                _gbnGen++;
                _gbnTimerRunning = true;
                Schedule(Math.Max(_now, _senderFree) + _p.EffectiveTimeoutMs, Kind.Timeout, _base, _gbnGen);
                // Go-Back-N: everything from base up to the last sent packet goes out again.
                for (var s = from; s < to; s++) SendData(s, true);
            }
            else
            {
                if (_acked[seq] || gen != _timerGen[seq]) return;
                _timeouts++;
                Emit("sender", "timeout", seq, true, _proto == ArqProtocol.StopAndWait ? "sim.arq.timeoutSaw" : "sim.arq.timeoutSr", ("seq", seq.ToString()));
                SendData(seq, true);
            }
        }

        private void OnAck(int packetIndex)
        {
            var ack = _packets[packetIndex];
            var n = ack.Seq;
            if (_proto == ArqProtocol.GoBackN)
            {
                if (n >= _base)
                {
                    Emit("sender", "ack", n, false, "sim.arq.ackCumulative", ("seq", n.ToString()));
                    _packets[packetIndex] = ack with { Outcome = "used" };
                    _base = n + 1;
                    for (var i = 0; i <= n; i++) _acked[i] = true;
                    _gbnGen++;
                    _gbnTimerRunning = false;
                    if (_base >= _p.Segments) { Finish(); return; }
                    if (_base < _next) { _gbnTimerRunning = true; Schedule(_now + _p.EffectiveTimeoutMs, Kind.Timeout, _base, _gbnGen); }
                    Emit("sender", "slide", _base, false, "sim.arq.slide", ("base", _base.ToString()));
                    FillWindow();
                }
                else
                {
                    _packets[packetIndex] = ack with { Outcome = "stale" };
                    Emit("sender", "ackStale", n, false, "sim.arq.ackStale", ("seq", n.ToString()));
                }
            }
            else
            {
                if (_acked[n])
                {
                    _packets[packetIndex] = ack with { Outcome = "stale" };
                    Emit("sender", "ackStale", n, false, "sim.arq.ackStale", ("seq", n.ToString()));
                    return;
                }
                _acked[n] = true;
                _timerGen[n]++;
                _packets[packetIndex] = ack with { Outcome = "used" };
                Emit("sender", "ack", n, false, "sim.arq.ackSingle", ("seq", n.ToString()));
                var before = _base;
                while (_base < _p.Segments && _acked[_base]) _base++;
                if (_base >= _p.Segments) { Finish(); return; }
                if (_base != before) Emit("sender", "slide", _base, false, "sim.arq.slide", ("base", _base.ToString()));
                FillWindow();
            }
        }

        private void Finish()
        {
            _doneAt = _now;
            Emit("sender", "done", _p.Segments, true, "sim.arq.done", ("segments", _p.Segments.ToString()), ("ms", _now.ToString("0")));
        }

        // ----- receiver -----

        private void OnData(int packetIndex)
        {
            var pkt = _packets[packetIndex];
            var seq = pkt.Seq;
            string outcome;
            switch (_proto)
            {
                case ArqProtocol.GoBackN:
                    if (seq == _rcvBase)
                    {
                        _received[seq] = true;
                        _delivered[seq] = true;
                        _rcvBase++;
                        outcome = "delivered";
                        Emit("receiver", "deliver", seq, false, "sim.arq.deliver", ("seq", seq.ToString()));
                    }
                    else if (seq < _rcvBase)
                    {
                        outcome = "duplicate";
                        Emit("receiver", "duplicate", seq, true, "sim.arq.duplicateGbn", ("seq", seq.ToString()), ("expected", _rcvBase.ToString()));
                    }
                    else
                    {
                        outcome = "discarded";
                        Emit("receiver", "discard", seq, true, "sim.arq.discardGbn", ("seq", seq.ToString()), ("expected", _rcvBase.ToString()));
                    }
                    // Cumulative ACK for the last packet delivered in order (nothing to say before the first one).
                    if (_rcvBase > 0) SendAck(_rcvBase - 1);
                    break;

                default:
                    if (seq >= _rcvBase && seq < _rcvBase + _p.WindowSize)
                    {
                        if (_received[seq])
                        {
                            outcome = "duplicate";
                            Emit("receiver", "duplicate", seq, true, "sim.arq.duplicateSr", ("seq", seq.ToString()));
                        }
                        else
                        {
                            _received[seq] = true;
                            outcome = seq == _rcvBase ? "delivered" : "buffered";
                            Emit("receiver", outcome == "delivered" ? "deliver" : "buffer", seq, outcome == "buffered", outcome == "delivered" ? "sim.arq.deliver" : "sim.arq.buffer", ("seq", seq.ToString()));
                        }
                        while (_rcvBase < _p.Segments && _received[_rcvBase]) { _delivered[_rcvBase] = true; _rcvBase++; }
                        SendAck(seq);
                    }
                    else if (seq < _rcvBase)
                    {
                        // Already delivered: the ACK was probably lost, so it is sent again.
                        outcome = "duplicate";
                        Emit("receiver", "duplicate", seq, true, "sim.arq.duplicateSr", ("seq", seq.ToString()));
                        SendAck(seq);
                    }
                    else
                    {
                        outcome = "discarded";
                        Emit("receiver", "discard", seq, true, "sim.arq.discardWindow", ("seq", seq.ToString()));
                    }
                    break;
            }
            _packets[packetIndex] = pkt with { Outcome = outcome };
        }

        private void SendAck(int n)
        {
            var attempt = _ackAttempts[n] = _ackAttempts.GetValueOrDefault(n) + 1;
            var lost = Prng.Lost(_p.Seed, 11, (ulong)n, (ulong)attempt, _p.LossRate);
            var arrive = _now + _p.RttMs / 2;
            var index = _packets.Count;
            _packets.Add(new ArqPacket(true, n, AckLabel(n), Math.Round(_now, 3), lost ? null : Math.Round(arrive, 3), false, lost ? "lost" : "pending"));
            Emit("receiver", "sendAck", n, false, "sim.arq.sendAck", ("seq", n.ToString()));
            if (lost)
            {
                _ackLost++;
                Emit("channel", "ackLost", n, true, "sim.arq.ackLost", ("seq", n.ToString()));
                return;
            }
            Schedule(arrive, Kind.Ack, n, 0, index);
        }
    }
}
