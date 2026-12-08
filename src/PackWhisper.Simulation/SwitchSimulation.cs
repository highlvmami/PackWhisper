namespace PackWhisper.Simulation;

/// <param name="Ports">One host hangs on each of the first <c>Ports</c> switch ports.</param>
/// <param name="AgingS">Table entries not refreshed for this long are removed.</param>
/// <param name="MoveHost">Half way through, one host is plugged into another port, so the table has to relearn.</param>
public sealed record SwitchParams(int Ports = 5, int Frames = 14, double AgingS = 30, bool MoveHost = true, ulong Seed = 1)
{
    public SwitchParams Normalize() => this with
    {
        Ports = Math.Clamp(Ports, 3, 8),
        Frames = Math.Clamp(Frames, 1, 60),
        AgingS = Math.Clamp(double.IsFinite(AgingS) ? AgingS : 30, 2, 600),
        Seed = Seed & Prng.SafeSeedMask,
    };
}

public sealed record MacEntry(string Mac, int Port, double ExpiresS);

public sealed record SwitchFrame(string Source, string Destination, int InPort);

/// <param name="Action">learn, flood, forward, filter (destination is on the arrival port), move.</param>
public sealed record SwitchStep(double TimeS, string Key, IReadOnlyDictionary<string, string> Args, bool Important, SwitchFrame? Frame, string Action, IReadOnlyList<int> OutPorts, IReadOnlyList<MacEntry> Table);

public sealed record SwitchStats(int Learned, int Floods, int Forwards, int Filtered, int Expired, int Moves);

public sealed record SwitchResult(SwitchParams Params, IReadOnlyList<string> HostMacs, IReadOnlyList<SwitchStep> Steps, SwitchStats Stats);

/// <summary>
/// K3 — a learning switch (Kurose &amp; Ross §6.4.3). For every frame: learn "source MAC is behind the arrival port", then look up
/// the destination. Unknown or broadcast: flood to every other port. Known: forward to that port only, or discard when it is the
/// arrival port. Entries expire after AgingS without a frame from that source.
/// </summary>
public static class SwitchSimulator
{
    public static string Mac(int host) => $"AA:00:00:00:00:{host + 1:X2}";

    public static SwitchResult Run(SwitchParams requested)
    {
        var p = requested.Normalize();
        var hostPort = Enumerable.Range(0, p.Ports).ToArray(); // host i sits on port i
        var macs = Enumerable.Range(0, p.Ports).Select(Mac).ToList();
        var table = new List<MacEntry>();
        var steps = new List<SwitchStep>();
        int learned = 0, floods = 0, forwards = 0, filtered = 0, expired = 0, moves = 0;
        double t = 0;
        var moveAt = p.MoveHost ? p.Frames / 2 : -1;
        var movedHost = (int)(Prng.Mix(p.Seed ^ 99) % (ulong)p.Ports);

        void Add(string key, bool important, SwitchFrame? frame, string action, IReadOnlyList<int> outPorts, params (string, string)[] args) =>
            steps.Add(new SwitchStep(Math.Round(t, 1), key, SimArgs.Of(args), important, frame, action, outPorts, table.OrderBy(x => x.Port).ToList()));

        for (var f = 0; f < p.Frames; f++)
        {
            t += 1 + Math.Round(Prng.Unit(p.Seed, 3, (ulong)f, 0) * p.AgingS * 0.35, 1);
            foreach (var gone in table.Where(x => x.ExpiresS <= t).OrderBy(x => x.ExpiresS).ToList())
            {
                table.Remove(gone);
                expired++;
                var saved = t; t = gone.ExpiresS;
                Add("sim.switch.expire", true, null, "expire", [], ("mac", gone.Mac), ("port", (gone.Port + 1).ToString()), ("seconds", SimArgs.N(p.AgingS)));
                t = saved;
            }

            if (f == moveAt)
            {
                var to = (hostPort[movedHost] + 1 + (int)(Prng.Mix(p.Seed ^ 7) % (ulong)(p.Ports - 1))) % p.Ports;
                moves++;
                Add("sim.switch.move", true, null, "move", [], ("mac", Mac(movedHost)), ("from", (hostPort[movedHost] + 1).ToString()), ("to", (to + 1).ToString()));
                hostPort[movedHost] = to;
            }

            var src = (int)(Prng.Mix(p.Seed ^ (ulong)(f * 31 + 11)) % (ulong)p.Ports);
            // About one frame in ten is a broadcast; otherwise a different host.
            var broadcast = Prng.Unit(p.Seed, 4, (ulong)f, 0) < 0.1;
            var dst = broadcast ? -1 : (src + 1 + (int)(Prng.Mix(p.Seed ^ (ulong)(f * 17 + 3)) % (ulong)(p.Ports - 1))) % p.Ports;
            // A host that moved sends from its new port; a frame for it still goes where the table says.
            var inPort = hostPort[src];
            var dstMac = broadcast ? "FF:FF:FF:FF:FF:FF" : Mac(dst);
            var frame = new SwitchFrame(Mac(src), dstMac, inPort + 1);

            var known = table.FindIndex(x => x.Mac == frame.Source);
            if (known < 0)
            {
                table.Add(new MacEntry(frame.Source, inPort, t + p.AgingS)); learned++;
                Add("sim.switch.learn", true, frame, "learn", [], ("mac", frame.Source), ("port", (inPort + 1).ToString()));
            }
            else
            {
                var moved = table[known].Port != inPort;
                table[known] = new MacEntry(frame.Source, inPort, t + p.AgingS);
                if (moved) { learned++; Add("sim.switch.relearn", true, frame, "learn", [], ("mac", frame.Source), ("port", (inPort + 1).ToString())); }
            }

            var entry = broadcast ? null : table.FirstOrDefault(x => x.Mac == dstMac);
            if (entry is null)
            {
                floods++;
                var outs = Enumerable.Range(0, p.Ports).Where(x => x != inPort).Select(x => x + 1).ToList();
                Add(broadcast ? "sim.switch.broadcast" : "sim.switch.flood", true, frame, "flood", outs, ("src", frame.Source), ("dst", dstMac), ("port", (inPort + 1).ToString()));
            }
            else if (entry.Port == inPort)
            {
                filtered++;
                Add("sim.switch.filter", false, frame, "filter", [], ("dst", dstMac), ("port", (inPort + 1).ToString()));
            }
            else
            {
                forwards++;
                Add("sim.switch.forward", false, frame, "forward", [entry.Port + 1], ("dst", dstMac), ("port", (entry.Port + 1).ToString()));
            }
        }
        return new SwitchResult(p, macs, steps, new SwitchStats(learned, floods, forwards, filtered, expired, moves));
    }
}
