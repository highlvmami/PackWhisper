namespace PackWhisper.Simulation;

public enum RoutingAlgorithm { LinkState, DistanceVector }

public sealed record RouterNode(string Id, double X, double Y);

public sealed record RouterLink(string A, string B, int Cost);

/// <param name="Source">Link-state: the router whose Dijkstra run is shown.</param>
/// <param name="BreakA">With <paramref name="BreakB"/>: this link fails after the first convergence.</param>
/// <param name="PoisonedReverse">Distance vector: a router tells its next hop that the destination is unreachable.</param>
public sealed record RoutingParams(
    IReadOnlyList<RouterNode>? Nodes = null,
    IReadOnlyList<RouterLink>? Links = null,
    RoutingAlgorithm Algorithm = RoutingAlgorithm.DistanceVector,
    string Source = "A",
    string? BreakA = null,
    string? BreakB = null,
    bool PoisonedReverse = false,
    int MaxRounds = 40)
{
    /// <summary>Distance vector treats this cost as "unreachable" (RIP uses 16), which ends counting to infinity.</summary>
    public const int Infinity = 16;

    public const int MaxNodes = 12;

    public static IReadOnlyList<RouterNode> DefaultNodes { get; } = [new("A", 120, 120), new("B", 300, 120), new("C", 480, 120), new("D", 120, 280)];

    public static IReadOnlyList<RouterLink> DefaultLinks { get; } = [new("A", "B", 1), new("B", "C", 1), new("A", "D", 1)];

    public RoutingParams Normalize()
    {
        var nodes = (Nodes is { Count: > 0 } ? Nodes : DefaultNodes)
            .Where(n => !string.IsNullOrWhiteSpace(n.Id)).GroupBy(n => n.Id.Trim()).Select(g => g.First() with { Id = g.Key[..Math.Min(g.Key.Length, 8)] })
            .Take(MaxNodes).ToList();
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var links = (Links ?? DefaultLinks)
            .Where(l => l.A != l.B && ids.Contains(l.A) && ids.Contains(l.B))
            .Select(l => new RouterLink(l.A, l.B, Math.Clamp(l.Cost, 1, 15)))
            .GroupBy(l => string.CompareOrdinal(l.A, l.B) < 0 ? (l.A, l.B) : (l.B, l.A)).Select(g => g.First()).ToList();
        var source = ids.Contains(Source) ? Source : nodes[0].Id;
        var broken = BreakA is not null && BreakB is not null && links.Any(l => Same(l, BreakA, BreakB));
        return this with
        {
            Nodes = nodes, Links = links, Source = source, MaxRounds = Math.Clamp(MaxRounds, 1, 60),
            BreakA = broken ? BreakA : null, BreakB = broken ? BreakB : null,
        };
    }

    internal static bool Same(RouterLink l, string a, string b) => (l.A == a && l.B == b) || (l.A == b && l.B == a);
}

/// <summary>One line of a routing table. Cost is <see cref="RoutingParams.Infinity"/> or more when unreachable.</summary>
public sealed record RouteEntry(string Dest, int Cost, string? NextHop, bool Settled = false);

public sealed record RoutingTable(string Router, IReadOnlyList<RouteEntry> Entries);

public sealed record RouteChange(string Router, string Dest, int OldCost, int NewCost, string? NextHop);

/// <param name="Phase">start, settle, relax, exchange, break, converged, stuck.</param>
public sealed record RoutingStep(
    int Round, string Phase, string Key, IReadOnlyDictionary<string, string> Args, bool Important,
    IReadOnlyList<RoutingTable> Tables, IReadOnlyList<RouteChange> Changes, IReadOnlyList<string> Highlight, bool LinkBroken);

public sealed record RoutingResult(RoutingParams Params, IReadOnlyList<RoutingStep> Steps, bool Converged, int Rounds, int Messages);

/// <summary>
/// K1 — routing. Link state: Dijkstra from one router (the same shortest-path result every router gets after flooding the
/// topology). Distance vector: synchronous Bellman-Ford rounds, every router recomputes
/// <c>D(x,y) = min over neighbours v of c(x,v) + D(v,y)</c> from the vectors its neighbours had in the previous round.
/// After a link failure this shows counting to infinity, and poisoned reverse as the remedy (Kurose &amp; Ross §5.2, §5.2.2).
/// </summary>
public static class RoutingSimulator
{
    public static RoutingResult Run(RoutingParams requested)
    {
        var p = requested.Normalize();
        return p.Algorithm == RoutingAlgorithm.LinkState ? LinkState(p) : DistanceVector(p);
    }

    // ----- link state -----

    private static RoutingResult LinkState(RoutingParams p)
    {
        var steps = new List<RoutingStep>();
        var links = p.Links!.ToList();
        Dijkstra(p, links, steps, 0, broken: false);
        if (p.BreakA is not null)
        {
            links.RemoveAll(l => RoutingParams.Same(l, p.BreakA, p.BreakB!));
            steps.Add(new RoutingStep(1, "break", "sim.route.lsBreak", SimArgs.Of(("a", p.BreakA), ("b", p.BreakB!)), true, [], [], [p.BreakA, p.BreakB!], true));
            Dijkstra(p, links, steps, 1, broken: true);
        }
        return new RoutingResult(p, steps, true, p.BreakA is null ? 0 : 1, 0);
    }

    private static void Dijkstra(RoutingParams p, List<RouterLink> links, List<RoutingStep> steps, int round, bool broken)
    {
        var ids = p.Nodes!.Select(n => n.Id).ToList();
        var dist = ids.ToDictionary(i => i, _ => int.MaxValue);
        var prevHop = ids.ToDictionary(i => i, _ => (string?)null); // first hop from the source
        var settled = new HashSet<string>();
        dist[p.Source] = 0;

        RoutingTable Table() => new(p.Source, ids.Select(i => new RouteEntry(i, dist[i] == int.MaxValue ? RoutingParams.Infinity : dist[i], prevHop[i], settled.Contains(i))).ToList());
        void Add(string phase, string key, bool important, IReadOnlyList<string> highlight, params (string, string)[] args) =>
            steps.Add(new RoutingStep(round, phase, key, SimArgs.Of(args), important, [Table()], [], highlight, broken));

        Add("start", "sim.route.lsStart", true, [p.Source], ("source", p.Source));
        while (true)
        {
            // Pick the unsettled router with the smallest known distance (ties: by name, so the run is deterministic).
            var next = ids.Where(i => !settled.Contains(i) && dist[i] != int.MaxValue).OrderBy(i => dist[i]).ThenBy(i => i, StringComparer.Ordinal).FirstOrDefault();
            if (next is null) break;
            settled.Add(next);
            Add("settle", "sim.route.lsSettle", true, [next], ("node", next), ("cost", dist[next].ToString()));
            foreach (var l in links.Where(l => l.A == next || l.B == next).OrderBy(l => l.A == next ? l.B : l.A, StringComparer.Ordinal))
            {
                var other = l.A == next ? l.B : l.A;
                if (settled.Contains(other)) continue;
                var alt = dist[next] + l.Cost;
                if (alt >= dist[other]) continue;
                var old = dist[other];
                dist[other] = alt;
                prevHop[other] = next == p.Source ? other : prevHop[next];
                Add("relax", old == int.MaxValue ? "sim.route.lsFound" : "sim.route.lsBetter", false, [next, other],
                    ("node", next), ("other", other), ("cost", alt.ToString()), ("old", old == int.MaxValue ? "∞" : old.ToString()));
            }
        }
        Add("converged", "sim.route.lsDone", true, [], ("source", p.Source));
    }

    // ----- distance vector -----

    private sealed class Dv(IReadOnlyList<string> ids)
    {
        public readonly Dictionary<string, Dictionary<string, (int Cost, string? Next)>> Table =
            ids.ToDictionary(n => n, n => ids.ToDictionary(d => d, d => d == n ? (0, (string?)n) : (RoutingParams.Infinity, (string?)null)));
    }

    private static RoutingResult DistanceVector(RoutingParams p)
    {
        var ids = p.Nodes!.Select(n => n.Id).ToList();
        var links = p.Links!.ToList();
        var dv = new Dv(ids);
        var steps = new List<RoutingStep>();
        var messages = 0;
        var round = 0;
        var broken = false;
        var brokeAt = -1;

        List<RoutingTable> Snapshot() => ids.Select(n => new RoutingTable(n, ids.Select(d => new RouteEntry(d, dv.Table[n][d].Cost, dv.Table[n][d].Next)).ToList())).ToList();
        int Degree(string n) => links.Count(l => l.A == n || l.B == n);

        steps.Add(new RoutingStep(0, "start", "sim.route.dvStart", SimArgs.Of(("poisoned", p.PoisonedReverse ? "1" : "0")), true, Snapshot(), [], [], false));
        var converged = false;
        var stable = 0;
        while (round < p.MaxRounds)
        {
            round++;
            // Every router reads the vectors its neighbours had at the end of the previous round.
            var old = dv.Table.ToDictionary(kv => kv.Key, kv => new Dictionary<string, (int Cost, string? Next)>(kv.Value));
            var changes = new List<RouteChange>();
            foreach (var x in ids)
            {
                messages += Degree(x);
                foreach (var y in ids.Where(y => y != x))
                {
                    var best = (Cost: RoutingParams.Infinity, Next: (string?)null);
                    foreach (var l in links.Where(l => l.A == x || l.B == x).OrderBy(l => l.A == x ? l.B : l.A, StringComparer.Ordinal))
                    {
                        var v = l.A == x ? l.B : l.A;
                        var advertised = old[v][y];
                        // Poisoned reverse: v routes to y through x, so it tells x "y is unreachable".
                        var cost = p.PoisonedReverse && advertised.Next == x && v != y ? RoutingParams.Infinity : advertised.Cost;
                        var total = Math.Min(RoutingParams.Infinity, l.Cost + cost);
                        if (total < best.Cost) best = (total, v);
                    }
                    var was = old[x][y];
                    if (best.Cost == was.Cost && (best.Next == was.Next || best.Cost >= RoutingParams.Infinity)) continue;
                    dv.Table[x][y] = best.Cost >= RoutingParams.Infinity ? (RoutingParams.Infinity, null) : best;
                    changes.Add(new RouteChange(x, y, was.Cost, best.Cost, best.Cost >= RoutingParams.Infinity ? null : best.Next));
                }
            }

            if (changes.Count == 0)
            {
                stable++;
                if (!broken && p.BreakA is not null)
                {
                    // Converged: now the link fails.
                    links.RemoveAll(l => RoutingParams.Same(l, p.BreakA, p.BreakB!));
                    broken = true;
                    brokeAt = round;
                    steps.Add(new RoutingStep(round, "break", "sim.route.dvBreak", SimArgs.Of(("a", p.BreakA), ("b", p.BreakB!)), true, Snapshot(), [], [p.BreakA, p.BreakB!], true));
                    continue;
                }
                converged = true;
                steps.Add(new RoutingStep(round, "converged", "sim.route.dvConverged", SimArgs.Of(("round", round.ToString())), true, Snapshot(), [], [], broken));
                break;
            }

            var maxCost = changes.Max(c => c.NewCost);
            var counting = broken && changes.Any(c => c.NewCost > c.OldCost && c.OldCost < RoutingParams.Infinity);
            steps.Add(new RoutingStep(round, "exchange", counting ? "sim.route.dvCounting" : "sim.route.dvRound",
                SimArgs.Of(("round", round.ToString()), ("changes", changes.Count.ToString()), ("max", maxCost.ToString())),
                counting || round == 1, Snapshot(), changes, changes.Select(c => c.Router).Distinct().ToList(), broken));
        }
        if (!converged)
            steps.Add(new RoutingStep(round, "stuck", "sim.route.dvStuck", SimArgs.Of(("rounds", round.ToString()), ("infinity", RoutingParams.Infinity.ToString())), true, Snapshot(), [], [], broken));
        _ = brokeAt;
        return new RoutingResult(p, steps, converged, round, messages);
    }
}
