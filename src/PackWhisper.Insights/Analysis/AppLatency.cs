using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <param name="Metric">rtt (TCP round trip), handshake (SYN to established), dns (query to answer) or http (request to response).</param>
/// <param name="Histogram">Number of samples per bucket; the upper bounds are in <see cref="AppLatencyResult.BoundsMs"/>, the last bucket is "more".</param>
public sealed record LatencyRow(string Group, string Metric, int Count, double MinMs, double P50Ms, double P90Ms, double P99Ms, double MaxMs, IReadOnlyList<int> Histogram);

public sealed record AppLatencyResult(IReadOnlyList<double> BoundsMs, IReadOnlyList<LatencyRow> Rows, string GroupedBy);

/// <summary>
/// Item 14: how fast each application (or each site, when the capture has no application information) was, as a distribution
/// and not only an average: median, 90th and 99th percentile and a histogram.
/// </summary>
public static class AppLatency
{
    public static readonly double[] Bounds = [10, 25, 50, 100, 250, 500, 1000];

    public static AppLatencyResult Build(AnalysisInput input)
    {
        var hasApps = input.Connections.Any(c => AnalysisInput.AppName(c).Length > 0);
        string GroupOf(Connection c) => hasApps ? (AnalysisInput.AppName(c) is { Length: > 0 } a ? a : "?") : AnalysisInput.BaseDomain(input.Host(c));
        var byKey = input.Connections.ToDictionary(c => c.Key);
        var samples = new Dictionary<(string Group, string Metric), List<double>>();

        void Add(string group, string metric, double ms)
        {
            if (ms < 0 || double.IsNaN(ms)) return;
            if (!samples.TryGetValue((group, metric), out var list)) samples[(group, metric)] = list = [];
            list.Add(ms);
        }

        foreach (var c in input.Connections.OfType<TcpConnection>())
        {
            var group = GroupOf(c);
            foreach (var s in c.Rtt.Samples) Add(group, "rtt", s.Rtt.TotalMilliseconds);
            var events = input.EventsByConnection[c.Key];
            var syn = events.FirstOrDefault(e => e.Kind == NetEventKind.TcpSyn);
            var done = events.FirstOrDefault(e => e.Kind == NetEventKind.TcpHandshakeComplete);
            if (syn is not null && done is not null) Add(group, "handshake", (done.Timestamp - syn.Timestamp).TotalMilliseconds);
        }

        foreach (var e in input.Events)
        {
            if (e is not MessageEvent { ResponseTime: { } rt } m) continue;
            var group = e.Connection is not null && byKey.TryGetValue(e.Connection.ToString(), out var c) ? GroupOf(c) : (e.Process?.Name ?? "?");
            if (m.Message is DnsMessage { IsResponse: true }) Add(hasApps ? (e.Process?.Name ?? group) : "DNS", "dns", rt.TotalMilliseconds);
            else if (m.Message is HttpMessage { IsRequest: false }) Add(group, "http", rt.TotalMilliseconds);
        }

        var rows = samples.Where(kv => kv.Value.Count > 0).Select(kv =>
        {
            var list = kv.Value.OrderBy(x => x).ToList();
            var histogram = new int[Bounds.Length + 1];
            foreach (var ms in list)
            {
                var i = Array.FindIndex(Bounds, b => ms < b);
                histogram[i < 0 ? Bounds.Length : i]++;
            }

            return new LatencyRow(kv.Key.Group, kv.Key.Metric, list.Count, list[0], DnsReport.Percentile(list, 0.5), DnsReport.Percentile(list, 0.9), DnsReport.Percentile(list, 0.99), list[^1], histogram);
        }).OrderByDescending(r => r.Count).ThenBy(r => r.Group).Take(200).ToArray();
        return new AppLatencyResult(Bounds, rows, hasApps ? "app" : "site");
    }
}
