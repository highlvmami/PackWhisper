namespace PackWhisper.Simulation;

public enum TcpAlgorithm { Tahoe, Reno, Cubic }

public enum TcpPhase { SlowStart, CongestionAvoidance, FastRecovery }

/// <param name="Segments">Number of MSS-sized segments to transfer.</param>
/// <param name="RttMs">Round-trip time without queueing.</param>
/// <param name="LossRate">Chance (0-1) that a data segment is lost on the path, besides drops from a full queue.</param>
/// <param name="BandwidthMbps">Bottleneck link rate.</param>
/// <param name="BufferPackets">Queue in front of the bottleneck (drop-tail).</param>
/// <param name="InitialSsthresh">Slow-start threshold at the start, in segments.</param>
/// <param name="RtoMs">Retransmission timeout; 0 picks max(200 ms, 3 × RTT).</param>
public sealed record TcpParams(
    int Segments = 300,
    int Mss = 1460,
    double RttMs = 100,
    double LossRate = 0,
    double BandwidthMbps = 10,
    int BufferPackets = 50,
    double InitialSsthresh = 64,
    double InitialCwnd = 1,
    double RtoMs = 0,
    ulong Seed = 1)
{
    public TcpParams Normalize() => this with
    {
        Segments = Math.Clamp(Segments, 1, 5000),
        Mss = Math.Clamp(Mss, 100, 9000),
        RttMs = Math.Clamp(double.IsFinite(RttMs) ? RttMs : 100, 1, 2000),
        LossRate = Math.Clamp(double.IsFinite(LossRate) ? LossRate : 0, 0, 0.5),
        BandwidthMbps = Math.Clamp(double.IsFinite(BandwidthMbps) ? BandwidthMbps : 10, 0.1, 10_000),
        BufferPackets = Math.Clamp(BufferPackets, 1, 5000),
        InitialSsthresh = Math.Clamp(double.IsFinite(InitialSsthresh) ? InitialSsthresh : 64, 2, 10_000),
        InitialCwnd = Math.Clamp(double.IsFinite(InitialCwnd) ? InitialCwnd : 1, 1, 100),
        RtoMs = Math.Clamp(double.IsFinite(RtoMs) ? RtoMs : 0, 0, 60_000),
        Seed = Seed & Prng.SafeSeedMask,
    };

    public double EffectiveRtoMs => RtoMs > 0 ? RtoMs : Math.Max(200, 3 * RttMs);

    /// <summary>Time to put one segment on the bottleneck link.</summary>
    public double TransmitMs => Mss * 8.0 / (BandwidthMbps * 1000.0);
}

/// <summary>One thing that happened. <see cref="Important"/> events (losses, timeouts, phase changes ...) are what step mode stops at by default.</summary>
public sealed record TcpEvent(double TimeMs, string Kind, int Seq, double Cwnd, double Ssthresh, TcpPhase Phase, bool Important, string Key, IReadOnlyDictionary<string, string> Args);

public sealed record TcpPoint(double TimeMs, double Cwnd, double Ssthresh, TcpPhase Phase);

public sealed record TcpStats(
    double DurationMs, double GoodputMbps, long Transmissions, int Retransmissions, int Timeouts, int FastRetransmits,
    int QueueDrops, int RandomDrops, double MaxCwnd, bool Completed);

public sealed record TcpResult(TcpAlgorithm Algorithm, TcpParams Params, IReadOnlyList<TcpPoint> Points, IReadOnlyList<TcpEvent> Events, TcpStats Stats, bool EventsTruncated);

/// <summary>
/// D1/D2 — TCP congestion control on a single bottleneck, event by event, in virtual time.
///
/// Model (all simplifications are listed in docs/SIMULATIONS.md): one sender, one receiver, a bottleneck link
/// with rate and drop-tail queue, a fixed propagation delay of RTT/2 each way, random loss on data segments, no ACK loss,
/// receiver sends one cumulative ACK per segment, sizes counted in segments (cwnd in MSS).
///
/// Theory (Kurose &amp; Ross §3.6-3.7):
/// - Slow start: cwnd grows by 1 MSS per ACK, so it doubles every RTT, until it reaches ssthresh.
/// - Congestion avoidance: about +1 MSS per RTT (cwnd += 1/cwnd per ACK).
/// - 3 duplicate ACKs: fast retransmit. Reno halves (ssthresh = cwnd/2) and enters fast recovery with cwnd = ssthresh + 3;
///   every further duplicate ACK adds 1; the first new ACK sets cwnd = ssthresh and returns to congestion avoidance.
///   Tahoe has no fast recovery: it drops to cwnd = 1 and slow-starts again.
/// - Timeout: ssthresh = cwnd/2, cwnd = 1 MSS, slow start, RTO doubles (up to 64×) until an ACK arrives.
/// - CUBIC (RFC 8312, simplified): after a loss ssthresh = 0.7 × cwnd and cwnd grows along W(t) = C(t-K)³ + Wmax with C = 0.4.
/// </summary>
public static class TcpSimulator
{
    public const int MaxEvents = 20_000;
    public const int MaxPoints = 4_000;
    private const double CubicC = 0.4, CubicBeta = 0.7;

    public static IReadOnlyList<TcpResult> Race(TcpParams parameters) =>
        Enum.GetValues<TcpAlgorithm>().Select(a => Run(parameters, a)).ToArray();

    public static TcpResult Run(TcpParams requested, TcpAlgorithm algorithm)
    {
        var p = requested.Normalize();
        var sim = new Session(p, algorithm);
        sim.Execute();
        return sim.Result();
    }

    private enum Kind { DataArrival, AckArrival, Timeout }

    private sealed class Session
    {
        private readonly TcpParams _p;
        private readonly TcpAlgorithm _algo;
        private readonly PriorityQueue<(Kind Kind, int Value, int Gen), (double Time, long Order)> _queue = new();
        private long _order;
        private double _now;

        // Sender state.
        private int _sndUna, _sndNxt, _highSent;
        private double _cwnd, _ssthresh;
        private TcpPhase _phase = TcpPhase.SlowStart;
        private int _dup;
        private int _backoff = 1;
        private int _timerGen;
        // CUBIC state.
        private double _wMax, _epochMs = -1, _k;

        // Receiver state.
        private readonly bool[] _received;
        private int _rcvNxt;

        // Bottleneck link.
        private readonly Queue<double> _departures = new();
        private double _linkFree;
        private readonly int[] _attempts;

        private readonly List<TcpEvent> _events = new();
        private readonly List<TcpPoint> _points = new();
        private bool _truncated;
        private double _lastPoint = double.NegativeInfinity;
        private int _retrans, _timeouts, _fast, _queueDrops, _randomDrops;
        private long _transmissions;
        private double _maxCwnd;
        private double _doneAt = -1;

        public Session(TcpParams p, TcpAlgorithm algo)
        {
            _p = p;
            _algo = algo;
            _cwnd = p.InitialCwnd;
            _ssthresh = p.InitialSsthresh;
            _received = new bool[p.Segments];
            _attempts = new int[p.Segments];
        }

        public void Execute()
        {
            Point(true);
            Emit("start", 0, true, "sim.tcp.start", ("algorithm", _algo.ToString()), ("segments", _p.Segments.ToString()));
            SendWhatFits();
            var steps = 0;
            while (_queue.TryDequeue(out var ev, out var key) && _doneAt < 0 && steps++ < 3_000_000)
            {
                _now = key.Time;
                if (_now > 600_000) break;
                switch (ev.Kind)
                {
                    case Kind.DataArrival: OnData(ev.Value); break;
                    case Kind.AckArrival: OnAck(ev.Value); break;
                    case Kind.Timeout: if (ev.Gen == _timerGen) OnTimeout(); break;
                }
            }
        }

        public TcpResult Result()
        {
            var done = _doneAt >= 0;
            var duration = done ? _doneAt : _now;
            var stats = new TcpStats(duration, done && duration > 0 ? _p.Segments * _p.Mss * 8.0 / (duration * 1000.0) : 0, _transmissions, _retrans, _timeouts, _fast,
                _queueDrops, _randomDrops, _maxCwnd, done);
            return new TcpResult(_algo, _p, _points, _events, stats, _truncated);
        }

        private void Schedule(double time, Kind kind, int value, int gen = 0) => _queue.Enqueue((kind, value, gen), (time, _order++));

        private void Emit(string kind, int seq, bool important, string key, params (string, string)[] args)
        {
            if (_events.Count >= MaxEvents && !important) { _truncated = true; return; }
            if (_events.Count >= MaxEvents * 2) { _truncated = true; return; }
            _events.Add(new TcpEvent(Math.Round(_now, 3), kind, seq, Math.Round(_cwnd, 3), Math.Round(_ssthresh, 3), _phase, important, key,
                args.ToDictionary(a => a.Item1, a => a.Item2)));
        }

        private void Point(bool force = false)
        {
            _maxCwnd = Math.Max(_maxCwnd, _cwnd);
            var point = new TcpPoint(Math.Round(_now, 3), Math.Round(_cwnd, 3), Math.Round(_ssthresh, 3), _phase);
            if (!force && _now - _lastPoint < _p.RttMs / 20 && _points.Count > 0)
            {
                // Inside the same short window only the latest value is kept, so a burst of ACKs ends on its final cwnd.
                _points[^1] = point with { TimeMs = _points[^1].TimeMs };
                return;
            }
            if (_points.Count >= MaxPoints) return;
            _lastPoint = _now;
            _points.Add(point);
        }

        private void SetPhase(TcpPhase phase, string key)
        {
            if (_phase == phase) return;
            _phase = phase;
            Point(true);
            Emit("phase", _sndUna, true, key);
        }

        // ----- sender -----

        private void SendWhatFits()
        {
            while (_sndNxt < _p.Segments && _sndNxt - _sndUna < Math.Floor(_cwnd + 1e-9)) Transmit(_sndNxt++);
        }

        private void Transmit(int seq)
        {
            var retransmit = seq < _highSent;
            _highSent = Math.Max(_highSent, seq + 1);
            _attempts[seq]++;
            _transmissions++;
            if (retransmit) _retrans++;
            Emit(retransmit ? "retransmit" : "send", seq, retransmit, retransmit ? "sim.tcp.retransmit" : "sim.tcp.send", ("seq", seq.ToString()), ("window", Math.Floor(_cwnd).ToString("0")));
            if (_timerGen == 0 || _sndUna == seq) ArmTimer();

            while (_departures.Count > 0 && _departures.Peek() <= _now) _departures.Dequeue();
            if (_departures.Count >= _p.BufferPackets)
            {
                _queueDrops++;
                Emit("drop", seq, true, "sim.tcp.dropQueue", ("seq", seq.ToString()), ("buffer", _p.BufferPackets.ToString()));
                return;
            }
            var departure = Math.Max(_now, _linkFree) + _p.TransmitMs;
            _linkFree = departure;
            _departures.Enqueue(departure);
            if (Prng.Lost(_p.Seed, 1, (ulong)seq, (ulong)_attempts[seq], _p.LossRate))
            {
                _randomDrops++;
                Emit("drop", seq, true, "sim.tcp.dropRandom", ("seq", seq.ToString()));
                return;
            }
            Schedule(departure + _p.RttMs / 2, Kind.DataArrival, seq);
        }

        private void ArmTimer()
        {
            _timerGen++;
            Schedule(_now + _p.EffectiveRtoMs * _backoff, Kind.Timeout, 0, _timerGen);
        }

        // ----- receiver -----

        private void OnData(int seq)
        {
            if (!_received[seq])
            {
                _received[seq] = true;
                while (_rcvNxt < _p.Segments && _received[_rcvNxt]) _rcvNxt++;
            }
            Schedule(_now + _p.RttMs / 2, Kind.AckArrival, _rcvNxt);
        }

        // ----- ACK processing -----

        private void OnAck(int ack)
        {
            if (ack > _sndUna)
            {
                var newly = ack - _sndUna;
                _sndUna = ack;
                _sndNxt = Math.Max(_sndNxt, _sndUna);
                _dup = 0;
                _backoff = 1;
                Emit("ack", ack, false, "sim.tcp.ack", ("ack", ack.ToString()));
                if (_sndUna >= _p.Segments)
                {
                    _doneAt = _now;
                    Point(true);
                    Emit("done", ack, true, "sim.tcp.done", ("segments", _p.Segments.ToString()), ("ms", _now.ToString("0")));
                    return;
                }
                if (_phase == TcpPhase.FastRecovery)
                {
                    _cwnd = _ssthresh;
                    StartEpochIfCubic();
                    SetPhase(TcpPhase.CongestionAvoidance, "sim.tcp.recoveryEnd");
                }
                else Grow(newly);
                Point();
                ArmTimer();
            }
            else if (ack == _sndUna && _sndNxt > _sndUna)
            {
                _dup++;
                Emit("dupAck", ack, _dup == 3, "sim.tcp.dupAck", ("ack", ack.ToString()), ("count", _dup.ToString()));
                if (_dup == 3) FastRetransmit();
                else if (_dup > 3 && _phase == TcpPhase.FastRecovery) { _cwnd += 1; Point(); }
            }
            SendWhatFits();
        }

        private void Grow(int newlyAcked)
        {
            for (var i = 0; i < newlyAcked; i++)
            {
                if (_cwnd < _ssthresh)
                {
                    _cwnd += 1;
                    if (_phase != TcpPhase.SlowStart) SetPhase(TcpPhase.SlowStart, "sim.tcp.slowStart");
                }
                else
                {
                    if (_phase == TcpPhase.SlowStart)
                    {
                        StartEpochIfCubic();
                        SetPhase(TcpPhase.CongestionAvoidance, "sim.tcp.reachedSsthresh");
                    }
                    if (_algo == TcpAlgorithm.Cubic) _cwnd += CubicIncrement();
                    else _cwnd += 1.0 / _cwnd;
                }
            }
        }

        private void StartEpochIfCubic()
        {
            if (_algo != TcpAlgorithm.Cubic) return;
            _epochMs = _now;
            if (_wMax <= 0) _wMax = _cwnd;
            _k = Math.Cbrt(Math.Max(0, _wMax * (1 - CubicBeta) / CubicC));
        }

        // CUBIC: aim for W(t + RTT) and close the gap over one RTT worth of ACKs.
        private double CubicIncrement()
        {
            if (_epochMs < 0) StartEpochIfCubic();
            var t = (_now - _epochMs) / 1000.0 + _p.RttMs / 1000.0;
            var target = CubicC * Math.Pow(t - _k, 3) + _wMax;
            // TCP-friendly floor: never grow slower than Reno would.
            var increment = target > _cwnd ? (target - _cwnd) / _cwnd : 1.0 / (100 * _cwnd);
            return Math.Min(increment, 0.5);
        }

        private void FastRetransmit()
        {
            _fast++;
            var before = _cwnd;
            if (_algo == TcpAlgorithm.Tahoe)
            {
                _ssthresh = Math.Max(_cwnd / 2, 2);
                _cwnd = 1;
                Emit("fastRetransmit", _sndUna, true, "sim.tcp.fastRetransmitTahoe", ("seq", _sndUna.ToString()), ("cwnd", before.ToString("0.#")), ("ssthresh", _ssthresh.ToString("0.#")));
                SetPhase(TcpPhase.SlowStart, "sim.tcp.slowStart");
                _sndNxt = _sndUna;
                Transmit(_sndNxt++);
                Point(true);
                return;
            }
            if (_algo == TcpAlgorithm.Cubic)
            {
                _wMax = _cwnd;
                _ssthresh = Math.Max(_cwnd * CubicBeta, 2);
            }
            else _ssthresh = Math.Max(_cwnd / 2, 2);
            _cwnd = _ssthresh + 3;
            _epochMs = -1;
            Emit("fastRetransmit", _sndUna, true, "sim.tcp.fastRetransmitReno", ("seq", _sndUna.ToString()), ("cwnd", before.ToString("0.#")), ("ssthresh", _ssthresh.ToString("0.#")));
            SetPhase(TcpPhase.FastRecovery, "sim.tcp.fastRecovery");
            Transmit(_sndUna);
            Point(true);
        }

        private void OnTimeout()
        {
            if (_sndUna >= _p.Segments) return;
            _timeouts++;
            var before = _cwnd;
            if (_algo == TcpAlgorithm.Cubic)
            {
                _wMax = _cwnd;
                _ssthresh = Math.Max(_cwnd * CubicBeta, 2);
            }
            else _ssthresh = Math.Max(_cwnd / 2, 2);
            _cwnd = 1;
            _dup = 0;
            _epochMs = -1;
            _backoff = Math.Min(_backoff * 2, 64);
            Emit("timeout", _sndUna, true, "sim.tcp.timeout", ("seq", _sndUna.ToString()), ("cwnd", before.ToString("0.#")), ("ssthresh", _ssthresh.ToString("0.#")), ("rto", (_p.EffectiveRtoMs * _backoff / 2).ToString("0")));
            SetPhase(TcpPhase.SlowStart, "sim.tcp.slowStart");
            // Go back: everything after the lost segment is sent again as the window allows.
            _sndNxt = _sndUna;
            Point(true);
            SendWhatFits();
            ArmTimer();
        }
    }
}
