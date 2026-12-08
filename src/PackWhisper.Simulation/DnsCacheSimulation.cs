using System.Text.RegularExpressions;

namespace PackWhisper.Simulation;

/// <param name="AtS">When the client asks (seconds).</param>
/// <param name="TtlS">TTL of the answer; 0 uses the scenario default.</param>
public sealed record DnsQuery(double AtS, string Name, int TtlS = 0);

/// <param name="ClientRttMs">Client to resolver round trip (what a cache hit costs).</param>
/// <param name="UpstreamRttMs">Resolver to one upstream server (root, TLD or authoritative).</param>
/// <param name="DelegationTtlS">How long the resolver remembers which servers are responsible for a TLD or a domain.</param>
public sealed record DnsCacheParams(double ClientRttMs = 10, double UpstreamRttMs = 40, int TtlS = 60, int DelegationTtlS = 3600, IReadOnlyList<DnsQuery>? Queries = null)
{
    public const int MaxQueries = 40;

    public static IReadOnlyList<DnsQuery> DefaultQueries { get; } =
    [
        new(0, "www.example.com"), new(5, "www.example.com"), new(12, "mail.example.com"), new(20, "www.example.org"),
        new(40, "www.example.com"), new(75, "www.example.com"), new(80, "www.example.org"), new(200, "www.example.com"),
    ];

    private static readonly Regex NamePattern = new(@"^(?=.{1,80}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,24}$", RegexOptions.Compiled);

    public DnsCacheParams Normalize() => this with
    {
        ClientRttMs = Math.Clamp(double.IsFinite(ClientRttMs) ? ClientRttMs : 10, 1, 500),
        UpstreamRttMs = Math.Clamp(double.IsFinite(UpstreamRttMs) ? UpstreamRttMs : 40, 1, 2000),
        TtlS = Math.Clamp(TtlS, 1, 86_400),
        DelegationTtlS = Math.Clamp(DelegationTtlS, 1, 604_800),
        Queries = (Queries is { Count: > 0 } ? Queries : DefaultQueries)
            .Select(q => new DnsQuery(Math.Clamp(double.IsFinite(q.AtS) ? q.AtS : 0, 0, 86_400), (q.Name ?? "").Trim().ToLowerInvariant().TrimEnd('.'), Math.Clamp(q.TtlS, 0, 86_400)))
            .Where(q => NamePattern.IsMatch(q.Name)).OrderBy(q => q.AtS).Take(MaxQueries).ToList(),
    };
}

public sealed record DnsCacheEntry(string Kind, string Name, double RemainingS);

/// <param name="Kind">hit, miss, expired (the answer was cached but its TTL ran out, so it is a miss).</param>
public sealed record DnsStep(double AtS, string Name, string Kind, int UpstreamQueries, IReadOnlyList<string> Path, double LatencyMs,
    string Key, IReadOnlyDictionary<string, string> Args, bool Important, IReadOnlyList<DnsCacheEntry> Cache);

public sealed record DnsStats(int Hits, int Misses, double AverageHitMs, double AverageMissMs);

public sealed record DnsCacheResult(DnsCacheParams Params, IReadOnlyList<DnsStep> Steps, DnsStats Stats);

/// <summary>
/// K5 — a caching resolver (Kurose &amp; Ross §2.4). Answers are cached for their TTL. On a miss the resolver walks down the tree,
/// but remembers which servers handle a TLD ("com") and a domain ("example.com"), so later misses start lower and cost fewer
/// round trips: root, TLD and authoritative = 3, TLD known = 2, domain known = 1.
/// Simplification: one answer record per name, no negative caching, no CNAME chains, no server failures.
/// </summary>
public static class DnsCacheSimulator
{
    public static DnsCacheResult Run(DnsCacheParams requested)
    {
        var p = requested.Normalize();
        var answers = new Dictionary<string, double>(); // name -> expires at
        var tlds = new Dictionary<string, double>();
        var domains = new Dictionary<string, double>();
        var steps = new List<DnsStep>();
        var hitMs = new List<double>();
        var missMs = new List<double>();

        foreach (var q in p.Queries!)
        {
            var t = q.AtS;
            // Forget what has expired; an expired answer to this very query stays long enough to be reported as "expired".
            foreach (var k in answers.Where(x => x.Value <= t && x.Key != q.Name).Select(x => x.Key).ToList()) answers.Remove(k);
            foreach (var k in tlds.Where(x => x.Value <= t).Select(x => x.Key).ToList()) tlds.Remove(k);
            foreach (var k in domains.Where(x => x.Value <= t).Select(x => x.Key).ToList()) domains.Remove(k);
            var labels = q.Name.Split('.');
            var tld = labels[^1];
            var domain = string.Join('.', labels[^2..]);
            var ttl = q.TtlS > 0 ? q.TtlS : p.TtlS;

            string kind; var path = new List<string>();
            if (answers.TryGetValue(q.Name, out var exp) && exp > t) kind = "hit";
            else
            {
                kind = answers.ContainsKey(q.Name) ? "expired" : "miss";
                answers.Remove(q.Name);
                if (!domains.ContainsKey(domain))
                {
                    if (!tlds.ContainsKey(tld)) { path.Add("root"); tlds[tld] = t + p.DelegationTtlS; }
                    path.Add("tld"); domains[domain] = t + p.DelegationTtlS;
                }
                path.Add("auth");
                answers[q.Name] = t + ttl;
            }
            var latency = p.ClientRttMs + path.Count * p.UpstreamRttMs;
            (kind == "hit" ? hitMs : missMs).Add(latency);
            var cache = answers.Select(a => new DnsCacheEntry("answer", a.Key, Math.Round(a.Value - t, 1)))
                .Concat(domains.Select(a => new DnsCacheEntry("domain", a.Key, Math.Round(a.Value - t, 1))))
                .Concat(tlds.Select(a => new DnsCacheEntry("tld", a.Key, Math.Round(a.Value - t, 1)))).ToList();
            var key = kind == "hit" ? "sim.dns.hit" : kind == "expired" ? "sim.dns.expired" : "sim.dns.miss";
            steps.Add(new DnsStep(t, q.Name, kind, path.Count, path, Math.Round(latency, 1), key,
                SimArgs.Of(("name", q.Name), ("ms", SimArgs.N(latency)), ("count", path.Count.ToString()), ("path", string.Join(" → ", path)), ("ttl", ttl.ToString())),
                kind != "hit" || steps.Count == 0, cache));
        }
        return new DnsCacheResult(p, steps, new DnsStats(hitMs.Count, missMs.Count, hitMs.Count == 0 ? 0 : Math.Round(hitMs.Average(), 1), missMs.Count == 0 ? 0 : Math.Round(missMs.Average(), 1)));
    }
}
