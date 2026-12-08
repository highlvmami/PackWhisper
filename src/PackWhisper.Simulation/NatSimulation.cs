namespace PackWhisper.Simulation;

/// <param name="Hosts">Devices behind the NAT (192.168.1.10, .11, ...).</param>
/// <param name="Flows">Outgoing connections to make-believe servers.</param>
/// <param name="IdleTimeoutS">A mapping that sees no packet for this long is removed.</param>
public sealed record NatParams(int Hosts = 3, int Flows = 8, string PublicIp = "203.0.113.5", int PortStart = 50000, double IdleTimeoutS = 30, ulong Seed = 1)
{
    public NatParams Normalize() => this with
    {
        Hosts = Math.Clamp(Hosts, 1, 8),
        Flows = Math.Clamp(Flows, 1, 30),
        PublicIp = System.Net.IPAddress.TryParse(PublicIp, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? ip.ToString() : "203.0.113.5",
        PortStart = Math.Clamp(PortStart, 1024, 60000),
        IdleTimeoutS = Math.Clamp(double.IsFinite(IdleTimeoutS) ? IdleTimeoutS : 30, 5, 300),
        Seed = Seed & Prng.SafeSeedMask,
    };
}

public sealed record NatEntry(string InternalIp, int InternalPort, int ExternalPort, string Remote, double ExpiresS);

/// <param name="Outcome">new (mapping created), translated, dropped (no mapping), expired (mapping removed after idling).</param>
public sealed record NatPacket(string Direction, string Source, string Destination, string? TranslatedSource, string? TranslatedDestination, string Outcome);

public sealed record NatStep(double TimeS, string Key, IReadOnlyDictionary<string, string> Args, bool Important, NatPacket? Packet, IReadOnlyList<NatEntry> Table);

public sealed record NatStats(int MappingsCreated, int Outgoing, int Incoming, int Dropped, int Expired, int PeakTable);

public sealed record NatResult(NatParams Params, IReadOnlyList<NatStep> Steps, NatStats Stats);

/// <summary>
/// K2 — NAT (Kurose &amp; Ross §4.3.3). A router with one public address rewrites (internal IP, port) to (public IP, new port) for
/// outgoing packets and keeps the pair in a table. A reply is translated back only when it matches a table entry: same external
/// port and it comes from the server the host talked to. Everything else is dropped. Entries idle for IdleTimeoutS disappear.
/// Simplification: ports are handed out one after another, TCP/UDP are not told apart, and no ICMP or fragmentation.
/// </summary>
public static class NatSimulator
{
    private static readonly (string Ip, int Port)[] Servers = [("93.184.216.34", 443), ("1.1.1.1", 53), ("142.250.74.14", 443), ("151.101.1.69", 80)];

    private sealed record Ev(double T, int Order, string Kind, int Flow, int Host, int InternalPort, int Server, int Late);

    public static NatResult Run(NatParams requested)
    {
        var p = requested.Normalize();
        var events = new List<Ev>();
        var order = 0;
        for (var k = 0; k < p.Flows; k++)
        {
            var host = k % p.Hosts;
            var port = 40000 + (int)(Prng.Mix(p.Seed ^ (ulong)(k * 7919 + 1)) % 20000);
            var server = (int)(Prng.Mix(p.Seed ^ (ulong)(k * 104729 + 5)) % (ulong)Servers.Length);
            var start = Math.Round(Prng.Unit(p.Seed, 1, (ulong)k, 0) * 40, 1);
            events.Add(new Ev(start, order++, "out", k, host, port, server, 0));
            events.Add(new Ev(start + 0.05, order++, "in", k, host, port, server, 0));
            // A second burst on the same connection; sometimes after the mapping has timed out.
            var gap = Math.Round(5 + Prng.Unit(p.Seed, 2, (ulong)k, 0) * (p.IdleTimeoutS * 1.6), 1);
            events.Add(new Ev(start + gap, order++, "out", k, host, port, server, 0));
            events.Add(new Ev(start + gap + 0.05, order++, "in", k, host, port, server, 0));
        }
        var end = events.Max(e => e.T);
        // A reply from the first server that arrives after the mapping is long gone, and a stranger probing a port.
        events.Add(new Ev(end + p.IdleTimeoutS + 5, order++, "late", 0, 0, 0, 0, 0));
        events.Add(new Ev(end + p.IdleTimeoutS + 8, order++, "probe", 0, 0, 0, 0, 0));

        var table = new List<NatEntry>();
        var steps = new List<NatStep>();
        var nextPort = p.PortStart;
        int created = 0, outgoing = 0, incoming = 0, dropped = 0, expired = 0, peak = 0;
        var lastSeen = new Dictionary<(string, int, string), double>();
        var lastExternal = 0;
        string Internal(int h) => $"192.168.1.{10 + h}";
        string Remote(int s) => $"{Servers[s].Ip}:{Servers[s].Port}";
        void Add(double t, string key, bool important, NatPacket? packet, params (string, string)[] args) =>
            steps.Add(new NatStep(Math.Round(t, 2), key, SimArgs.Of(args), important, packet, table.ToList()));

        foreach (var e in events.OrderBy(e => e.T).ThenBy(e => e.Order))
        {
            foreach (var gone in table.Where(x => x.ExpiresS <= e.T).OrderBy(x => x.ExpiresS).ToList())
            {
                table.Remove(gone);
                expired++;
                Add(gone.ExpiresS, "sim.nat.expire", true, new NatPacket("-", $"{gone.InternalIp}:{gone.InternalPort}", gone.Remote, null, null, "expired"),
                    ("internal", $"{gone.InternalIp}:{gone.InternalPort}"), ("external", $"{p.PublicIp}:{gone.ExternalPort}"), ("seconds", SimArgs.N(p.IdleTimeoutS)));
            }

            switch (e.Kind)
            {
                case "out":
                {
                    outgoing++;
                    var ip = Internal(e.Host);
                    var remote = Remote(e.Server);
                    var src = $"{ip}:{e.InternalPort}";
                    var idx = table.FindIndex(x => x.InternalIp == ip && x.InternalPort == e.InternalPort && x.Remote == remote);
                    if (idx < 0)
                    {
                        var entry = new NatEntry(ip, e.InternalPort, nextPort++, remote, e.T + p.IdleTimeoutS);
                        table.Add(entry);
                        created++;
                        peak = Math.Max(peak, table.Count);
                        lastExternal = entry.ExternalPort;
                        Add(e.T, "sim.nat.outNew", true, new NatPacket("out", src, remote, $"{p.PublicIp}:{entry.ExternalPort}", null, "new"),
                            ("internal", src), ("remote", remote), ("external", $"{p.PublicIp}:{entry.ExternalPort}"));
                    }
                    else
                    {
                        table[idx] = table[idx] with { ExpiresS = e.T + p.IdleTimeoutS };
                        Add(e.T, "sim.nat.outKnown", false, new NatPacket("out", src, remote, $"{p.PublicIp}:{table[idx].ExternalPort}", null, "translated"),
                            ("internal", src), ("external", $"{p.PublicIp}:{table[idx].ExternalPort}"));
                    }
                    break;
                }
                case "in":
                {
                    incoming++;
                    var ip = Internal(e.Host);
                    var remote = Remote(e.Server);
                    var entry = table.FirstOrDefault(x => x.InternalIp == ip && x.InternalPort == e.InternalPort && x.Remote == remote);
                    if (entry is null) { dropped++; Add(e.T, "sim.nat.inNoEntry", true, new NatPacket("in", remote, $"{p.PublicIp}:?", null, null, "dropped"), ("remote", remote)); break; }
                    table[table.IndexOf(entry)] = entry with { ExpiresS = e.T + p.IdleTimeoutS };
                    Add(e.T, "sim.nat.inMatch", false, new NatPacket("in", remote, $"{p.PublicIp}:{entry.ExternalPort}", null, $"{entry.InternalIp}:{entry.InternalPort}", "translated"),
                        ("remote", remote), ("external", $"{p.PublicIp}:{entry.ExternalPort}"), ("internal", $"{entry.InternalIp}:{entry.InternalPort}"));
                    break;
                }
                case "late":
                    incoming++; dropped++;
                    Add(e.T, "sim.nat.inLate", true, new NatPacket("in", Remote(0), $"{p.PublicIp}:{(lastExternal == 0 ? p.PortStart : p.PortStart)}", null, null, "dropped"),
                        ("remote", Remote(0)), ("external", $"{p.PublicIp}:{p.PortStart}"));
                    break;
                default:
                    incoming++; dropped++;
                    Add(e.T, "sim.nat.inProbe", true, new NatPacket("in", "198.51.100.7:4444", $"{p.PublicIp}:{p.PortStart + 1}", null, null, "dropped"),
                        ("remote", "198.51.100.7:4444"), ("external", $"{p.PublicIp}:{p.PortStart + 1}"));
                    break;
            }
        }
        return new NatResult(p, steps, new NatStats(created, outgoing, incoming, dropped, expired, peak));
    }
}
