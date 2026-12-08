using System.Net;
using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <summary>Adjustable limits of F3. Defaults are deliberately high: a hint, not an alarm.</summary>
public sealed record SuspiciousThresholds(
    int PortScanPorts = 15,
    double PortScanWindowSeconds = 10,
    int FailedConnections = 10,
    int LongNameLength = 40,
    double RandomNameEntropy = 3.6)
{
    public static SuspiciousThresholds Default { get; } = new();
}

/// <summary>
/// F3 — suspicious traffic hints: port scans, unusual ports, many failed connections and long or random-looking DNS names.
/// Each finding carries a key for "why this was flagged" and a matching ".benign" text.
/// </summary>
public static class SuspiciousTraffic
{
    /// <summary>Ports that ordinary programs use all the time; anything else above 1023 is "unusual" (a notice only).</summary>
    private static readonly HashSet<int> CommonPorts =
    [
        20, 21, 22, 23, 25, 53, 67, 68, 80, 110, 123, 143, 389, 443, 465, 500, 587, 636, 853, 993, 995, 1194, 1900, 3389, 4500,
        5222, 5228, 5353, 5355, 8080, 8443, 3478, 3479, 19302, 1935, 8000, 8008, 8888, 9000, 9001, 5938, 3000, 5000, 7000, 7777,
    ];

    public static IReadOnlyList<Finding> Analyze(AnalysisInput input, SuspiciousThresholds? limits = null)
    {
        limits ??= SuspiciousThresholds.Default;
        var findings = new List<Finding>();
        PortScans(input, limits, findings);
        FailedConnections(input, limits, findings);
        UnusualPorts(input, findings);
        DnsNames(input, limits, findings);
        return findings.OrderBy(f => f.Time).ToArray();
    }

    // A port scan opens connections to many different ports of one host in a short time.
    private static void PortScans(AnalysisInput input, SuspiciousThresholds limits, List<Finding> findings)
    {
        var window = TimeSpan.FromSeconds(limits.PortScanWindowSeconds);
        foreach (var group in input.Connections.Where(c => c.Transport == "tcp").GroupBy(c => (c.Client.Address, Server: c.Server.Address)))
        {
            var attempts = group.OrderBy(c => c.FirstSeen).ToList();
            var start = 0;
            var ports = new Dictionary<int, int>();
            var reported = false;
            for (var end = 0; end < attempts.Count && !reported; end++)
            {
                ports[attempts[end].Server.Port] = ports.GetValueOrDefault(attempts[end].Server.Port) + 1;
                while (attempts[end].FirstSeen - attempts[start].FirstSeen > window)
                {
                    var p = attempts[start].Server.Port;
                    if (--ports[p] == 0) ports.Remove(p);
                    start++;
                }
                if (ports.Count < limits.PortScanPorts) continue;
                reported = true;
                findings.Add(new Finding($"portscan:{group.Key.Address}>{group.Key.Server}", InsightLevel.Warning, "findings.portScan",
                    new Dictionary<string, string>
                    {
                        ["from"] = group.Key.Address.ToString(), ["to"] = group.Key.Server.ToString(),
                        ["ports"] = ports.Count.ToString(), ["seconds"] = limits.PortScanWindowSeconds.ToString("0.#"),
                    },
                    attempts[start].FirstSeen.ToUnixTimeMilliseconds(), attempts[start].Key, []));
            }
        }
    }

    // Connections that never completed the handshake or ended in a reset.
    private static void FailedConnections(AnalysisInput input, SuspiciousThresholds limits, List<Finding> findings)
    {
        var failed = input.Connections.OfType<TcpConnection>()
            .Where(c => !c.JoinedMidStream && (!c.HandshakeComplete || c.WasReset))
            .ToList();
        foreach (var group in failed.GroupBy(c => c.Process?.Name ?? "").Where(g => g.Count() >= limits.FailedConnections))
        {
            var first = group.OrderBy(c => c.FirstSeen).First();
            findings.Add(new Finding($"failed:{group.Key}", InsightLevel.Notice, "findings.failedConnections",
                new Dictionary<string, string> { ["count"] = group.Count().ToString(), ["app"] = group.Key },
                first.FirstSeen.ToUnixTimeMilliseconds(), first.Key, []));
        }
        // Without an application name the grouping above merges everything; also report per remote host.
        foreach (var group in failed.GroupBy(c => c.Server.Address).Where(g => g.Count() >= limits.FailedConnections && g.Select(c => c.Server.Port).Distinct().Count() < limits.PortScanPorts))
        {
            var first = group.OrderBy(c => c.FirstSeen).First();
            findings.Add(new Finding($"failedhost:{group.Key}", InsightLevel.Notice, "findings.failedToHost",
                new Dictionary<string, string> { ["count"] = group.Count().ToString(), ["host"] = group.Key.ToString() },
                first.FirstSeen.ToUnixTimeMilliseconds(), first.Key, []));
        }
    }

    /// <summary>The connection really carried traffic: its handshake finished, or it was already running when the capture began.</summary>
    internal static bool Established(TcpConnection c) => c.HandshakeComplete || c.JoinedMidStream;

    private static void UnusualPorts(AnalysisInput input, List<Finding> findings)
    {
        var rows = input.Connections.OfType<TcpConnection>().Where(c => Established(c) && AnalysisInput.ClientIsLocal(c))
            .Where(c => c.Server.Port > 1023 && !CommonPorts.Contains(c.Server.Port))
            .GroupBy(c => (App: AnalysisInput.AppName(c), c.Server.Port));
        foreach (var g in rows)
        {
            var first = g.OrderBy(c => c.FirstSeen).First();
            findings.Add(new Finding($"port:{g.Key.App}:{g.Key.Port}", InsightLevel.Info, "findings.unusualPort",
                new Dictionary<string, string> { ["port"] = g.Key.Port.ToString(), ["app"] = g.Key.App, ["host"] = input.Host(first), ["count"] = g.Count().ToString() },
                first.FirstSeen.ToUnixTimeMilliseconds(), first.Key, []));
        }
    }

    // Very long names or names that look random (high character entropy) are typical of tunnelling and malware,
    // but also of CDNs and tracking ids. Reported as a notice with that caveat.
    private static void DnsNames(AnalysisInput input, SuspiciousThresholds limits, List<Finding> findings)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in input.Events)
        {
            if (e is not MessageEvent { Message: DnsMessage { IsResponse: false } dns } m || dns.QueryName is not { } name) continue;
            if (!seen.Add(name)) continue;
            var labels = name.TrimEnd('.').Split('.');
            var longest = labels.OrderByDescending(l => l.Length).First();
            var tooLong = name.Length > limits.LongNameLength || longest.Length > limits.LongNameLength / 2 + 8;
            var random = longest.Length >= 12 && Entropy(longest) >= limits.RandomNameEntropy && longest.Any(char.IsDigit);
            if (!tooLong && !random) continue;
            findings.Add(new Finding($"dns:{name}", InsightLevel.Notice, tooLong ? "findings.longDnsName" : "findings.randomDnsName",
                new Dictionary<string, string> { ["name"] = name, ["length"] = name.Length.ToString() },
                m.Timestamp.ToUnixTimeMilliseconds(), m.Connection?.ToString(), m.PacketNumbers));
        }
    }

    /// <summary>Shannon entropy in bits per character: English words ≈ 2.5–3.2, random base32/hex ≈ 3.7–4.5.</summary>
    public static double Entropy(string text)
    {
        if (text.Length == 0) return 0;
        var counts = text.ToLowerInvariant().GroupBy(c => c).Select(g => g.Count());
        return -counts.Sum(n => (double)n / text.Length * Math.Log2((double)n / text.Length));
    }
}
