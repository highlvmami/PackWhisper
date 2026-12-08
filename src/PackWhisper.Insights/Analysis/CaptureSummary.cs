using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <summary>
/// Metadata-only summary of a capture (no packets, no payload): what N1 compares.
/// Can be saved as a small JSON file, so two captures from different days can be compared.
/// </summary>
public sealed record CaptureSummary(
    string Label,
    double DurationSeconds,
    long Packets,
    int Connections,
    long Bytes,
    IReadOnlyDictionary<string, long> Apps,
    IReadOnlyDictionary<string, long> Countries,
    IReadOnlyDictionary<string, long> Protocols,
    IReadOnlyDictionary<string, long> Domains,
    double? AvgRttMs,
    double? RetransmissionPercent,
    int? Quality)
{
    public static CaptureSummary From(AnalysisInput input, string label)
    {
        var tcpUdp = input.Connections.Where(c => c.Transport is "tcp" or "udp").ToList();
        long Bytes(Connection c) => c.BytesFromClient + c.BytesFromServer;

        var apps = tcpUdp.GroupBy(AnalysisInput.AppName).ToDictionary(g => g.Key, g => g.Sum(Bytes));
        var countries = new Dictionary<string, long>();
        foreach (var c in tcpUdp)
        {
            var country = input.CountryOf(AnalysisInput.RemoteAddress(c));
            if (country is not null) countries[country] = countries.GetValueOrDefault(country) + Bytes(c);
        }
        var protocols = input.Packets.GroupBy(p => p.Protocol).ToDictionary(g => g.Key, g => (long)g.Count());
        var domains = tcpUdp.GroupBy(c => AnalysisInput.BaseDomain(input.Host(c))).ToDictionary(g => g.Key, g => g.Sum(Bytes));

        var times = input.Packets.Count > 0
            ? (input.Packets.Min(p => p.Timestamp), input.Packets.Max(p => p.Timestamp))
            : tcpUdp.Count > 0 ? (tcpUdp.Min(c => c.FirstSeen), tcpUdp.Max(c => c.LastSeen)) : (default, default);

        var tcp = tcpUdp.OfType<TcpConnection>().ToList();
        var rtt = tcp.Where(c => c.Rtt.Count > 0).Select(c => c.Rtt.Average.TotalMilliseconds).ToList();
        var data = 0L;
        var retrans = 0L;
        foreach (var e in input.Events.OfType<TcpEvent>())
        {
            if (e.PayloadLength > 0) data++;
            if (e.Kind is NetEventKind.TcpRetransmission or NetEventKind.TcpFastRetransmission) retrans++;
        }
        var quality = QualityScore.Calculate(input);
        return new CaptureSummary(label, (times.Item2 - times.Item1).TotalSeconds, input.Packets.Count, tcpUdp.Count, tcpUdp.Sum(Bytes),
            apps, countries, protocols, domains, rtt.Count > 0 ? Math.Round(rtt.Average(), 2) : null,
            data > 0 ? Math.Round(retrans * 100.0 / data, 3) : null, quality.Score);
    }
}

/// <summary>One line of a comparison: a key and its value in A and B.</summary>
public sealed record CompareRow(string Key, long A, long B)
{
    public long Delta => B - A;
    public string Change => A == 0 && B == 0 || A == B ? "same" : A == 0 ? "added" : B == 0 ? "removed" : "changed";
}

public sealed record Comparison(
    CaptureSummary A, CaptureSummary B,
    IReadOnlyList<CompareRow> Apps, IReadOnlyList<CompareRow> Countries, IReadOnlyList<CompareRow> Protocols, IReadOnlyList<CompareRow> Domains);

/// <summary>N1 — two captures side by side ("what changed when I turned on the VPN?").</summary>
public static class CaptureComparison
{
    public static Comparison Compare(CaptureSummary a, CaptureSummary b, int maxRows = 40) =>
        new(a, b, Rows(a.Apps, b.Apps, maxRows), Rows(a.Countries, b.Countries, maxRows), Rows(a.Protocols, b.Protocols, maxRows), Rows(a.Domains, b.Domains, maxRows));

    private static IReadOnlyList<CompareRow> Rows(IReadOnlyDictionary<string, long> a, IReadOnlyDictionary<string, long> b, int max) =>
        a.Keys.Union(b.Keys)
            .Select(k => new CompareRow(k, a.GetValueOrDefault(k), b.GetValueOrDefault(k)))
            .OrderByDescending(r => Math.Max(r.A, r.B))
            .Take(max)
            .ToArray();
}
