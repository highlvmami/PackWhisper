namespace PackWhisper.Simulation;

public enum MacProtocol { PureAloha, SlottedAloha, CsmaCd }

/// <param name="Load">New frames offered per frame time, summed over all stations (G).</param>
/// <param name="FrameTicks">Length of one frame in ticks; a tick is the unit of time of this model.</param>
public sealed record MacParams(MacProtocol Protocol = MacProtocol.PureAloha, int Stations = 10, double Load = 0.5, int FrameTicks = 10, int RunTicks = 20_000, ulong Seed = 1)
{
    public const int TraceTicks = 400;

    public MacParams Normalize() => this with
    {
        Stations = Math.Clamp(Stations, 2, 30),
        Load = Math.Clamp(double.IsFinite(Load) ? Load : 0.5, 0.01, 5),
        FrameTicks = Math.Clamp(FrameTicks, 4, 50),
        RunTicks = Math.Clamp(RunTicks, 2_000, 100_000),
        Seed = Seed & Prng.SafeSeedMask,
    };
}

/// <param name="Outcome">success, collision, jam (CSMA/CD only: the short jam signal after a collision).</param>
public sealed record MacSegment(int Station, int StartTick, int EndTick, string Outcome);

public sealed record MacEvent(double TimeMs, string Key, IReadOnlyDictionary<string, string> Args, bool Important);

public sealed record MacStats(double Throughput, int Successes, int Collisions, double AverageAttempts);

public sealed record SweepPoint(double Load, double PureAloha, double SlottedAloha, double CsmaCd);

public sealed record MacResult(MacParams Params, IReadOnlyList<MacSegment> Trace, IReadOnlyList<MacEvent> Events, MacStats Stats, IReadOnlyList<SweepPoint> Sweep);

/// <summary>
/// K4 — shared medium access (Kurose &amp; Ross §6.3). All three protocols see the same traffic: each idle station gets a new frame in a
/// tick with probability Load / (Stations x FrameTicks), so Load is the number of new frames per frame time.
/// Pure ALOHA: send at once; frames that overlap in time are all lost; retry after a random wait.
/// Slotted ALOHA: send only at slot starts (slot = frame time); two or more senders in a slot collide.
/// CSMA/CD: listen first; if the medium is free, send. Senders starting in the same 2-tick contention slot collide, stop after a short
/// jam signal and wait a random 0..2^n-1 slots (binary exponential backoff, n counts collisions, at most 10; give up after 16).
/// Simplification: a collision is detected after one contention slot and propagation delay is otherwise zero.
/// Throughput S is the share of time that carries successful frames.
/// </summary>
public static class MacSimulator
{
    public static MacResult Run(MacParams requested)
    {
        var p = requested.Normalize();
        var main = Simulate(p, p.Protocol, p.RunTicks, MacParams.TraceTicks);
        var loads = new[] { 0.1, 0.2, 0.3, 0.5, 0.75, 1.0, 1.5, 2.0, 3.0 };
        var sweepTicks = Math.Min(p.RunTicks, 20_000);
        var sweep = loads.Select(g =>
        {
            var q = p with { Load = g };
            return new SweepPoint(g,
                Round(Simulate(q, MacProtocol.PureAloha, sweepTicks, 0).Stats.Throughput),
                Round(Simulate(q, MacProtocol.SlottedAloha, sweepTicks, 0).Stats.Throughput),
                Round(Simulate(q, MacProtocol.CsmaCd, sweepTicks, 0).Stats.Throughput));
        }).ToList();
        return main with { Sweep = sweep };
    }

    private static double Round(double v) => Math.Round(v, 3);

    private sealed class Station
    {
        public bool Has;
        public int Collisions;
        public int Attempts;
        public int NextTry;
        public int TxEnd = -1;
        public int TxStart;
        public bool Hit;
    }

    private static MacResult Simulate(MacParams p, MacProtocol protocol, int ticks, int traceTicks)
    {
        var st = Enumerable.Range(0, p.Stations).Select(_ => new Station()).ToArray();
        var trace = new List<MacSegment>();
        var events = new List<MacEvent>();
        var arrival = p.Load / (p.Stations * p.FrameTicks);
        int successes = 0, collisions = 0, okTicks = 0, attemptsTotal = 0;
        var busyUntil = 0;

        void Ev(int t, string key, bool imp, params (string, string)[] a) { if (t < traceTicks) events.Add(new MacEvent(t, key, SimArgs.Of(a), imp)); }
        void Seg(int s, int a, int b, string o) { if (a < traceTicks) trace.Add(new MacSegment(s, a, Math.Min(b, traceTicks), o)); }
        ulong draw = 0;
        double Rand() => Prng.Unit(p.Seed, (ulong)protocol + 10, draw++, 0);
        string Name(int i) => $"S{i + 1}";

        for (var t = 0; t < ticks; t++)
        {
            for (var i = 0; i < st.Length; i++)
                if (!st[i].Has && Rand() < arrival) { st[i].Has = true; st[i].NextTry = t; st[i].Collisions = 0; st[i].Attempts = 0; }

            if (protocol == MacProtocol.PureAloha)
            {
                // Finish transmissions that end now.
                foreach (var (s, i) in st.Select((s, i) => (s, i)).Where(x => x.s.TxEnd == t))
                {
                    s.TxEnd = -1;
                    if (s.Hit)
                    {
                        collisions++; s.Collisions++; s.Hit = false;
                        Seg(i, s.TxStart, t, "collision");
                        Ev(t, "sim.mac.collision", true, ("station", Name(i)));
                        s.NextTry = t + 1 + (int)(Rand() * 8 * p.FrameTicks);
                        Ev(t, "sim.mac.backoffAloha", false, ("station", Name(i)), ("ticks", (s.NextTry - t).ToString()));
                    }
                    else { successes++; okTicks += p.FrameTicks; attemptsTotal += s.Attempts; s.Has = false; Seg(i, s.TxStart, t, "success"); Ev(t, "sim.mac.success", false, ("station", Name(i))); }
                }
                for (var i = 0; i < st.Length; i++)
                {
                    var s = st[i];
                    if (!s.Has || s.TxEnd >= 0 || s.NextTry > t) continue;
                    var active = st.Where(o => o.TxEnd >= 0).ToList();
                    s.TxStart = t; s.TxEnd = t + p.FrameTicks; s.Attempts++; s.Hit = false;
                    Ev(t, "sim.mac.start", false, ("station", Name(i)));
                    if (active.Count > 0) { s.Hit = true; foreach (var o in active) o.Hit = true; }
                }
            }
            else if (protocol == MacProtocol.SlottedAloha)
            {
                if (t % p.FrameTicks != 0) continue;
                var ready = Enumerable.Range(0, st.Length).Where(i => st[i].Has && st[i].NextTry <= t).ToList();
                if (ready.Count == 1)
                {
                    var i = ready[0]; successes++; okTicks += p.FrameTicks; st[i].Attempts++; attemptsTotal += st[i].Attempts; st[i].Has = false;
                    Seg(i, t, t + p.FrameTicks, "success"); Ev(t, "sim.mac.success", false, ("station", Name(i)));
                }
                else if (ready.Count > 1)
                {
                    foreach (var i in ready)
                    {
                        collisions++; st[i].Attempts++; st[i].Collisions++;
                        Seg(i, t, t + p.FrameTicks, "collision");
                        st[i].NextTry = t + p.FrameTicks * (1 + (int)(Rand() * 8));
                    }
                    Ev(t, "sim.mac.collisionSlot", true, ("stations", string.Join(", ", ready.Select(Name))));
                }
            }
            else
            {
                if (t < busyUntil) continue;
                var ready = Enumerable.Range(0, st.Length).Where(i => st[i].Has && st[i].NextTry <= t).ToList();
                if (ready.Count == 0) continue;
                if (ready.Count == 1)
                {
                    var i = ready[0]; successes++; okTicks += p.FrameTicks; st[i].Attempts++; attemptsTotal += st[i].Attempts; st[i].Has = false;
                    busyUntil = t + p.FrameTicks;
                    Seg(i, t, busyUntil, "success"); Ev(t, "sim.mac.sendCsma", false, ("station", Name(i)));
                    continue;
                }
                // Two or more started within the same contention slot: collision, jam, backoff.
                busyUntil = t + 2;
                Ev(t, "sim.mac.collisionCsma", true, ("stations", string.Join(", ", ready.Select(Name))));
                foreach (var i in ready)
                {
                    var s = st[i];
                    collisions++; s.Attempts++; s.Collisions++;
                    Seg(i, t, t + 2, "jam");
                    if (s.Collisions >= 16) { s.Has = false; Ev(t, "sim.mac.giveUp", true, ("station", Name(i))); continue; }
                    var k = Math.Min(s.Collisions, 10);
                    var slots = (int)(Rand() * (1 << k));
                    s.NextTry = t + 2 + slots * 2;
                    Ev(t, "sim.mac.backoffCsma", false, ("station", Name(i)), ("n", k.ToString()), ("slots", slots.ToString()), ("max", ((1 << k) - 1).ToString()));
                }
            }
        }
        var stats = new MacStats(okTicks / (double)ticks, successes, collisions, successes == 0 ? 0 : Math.Round(attemptsTotal / (double)successes, 2));
        return new MacResult(p with { Protocol = protocol }, trace, events, stats, []);
    }
}
