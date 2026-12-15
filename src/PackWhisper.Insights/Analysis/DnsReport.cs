using PackWhisper.Core.Tracking;

namespace PackWhisper.Insights.Analysis;

public sealed record DnsNameRow(string Name, int Queries, int Failures, int Unanswered, double? AverageMs, double? MaxMs);

public sealed record DnsEncryptedRow(string Kind, string Host, string Connection, long Bytes);

public sealed record DnsReportResult(
    int Queries, int Answered, int Failures, int Unanswered, double? MedianMs, double? P90Ms,
    IReadOnlyList<DnsNameRow> Names, IReadOnlyList<DnsNameRow> Problems, IReadOnlyList<DnsHistoryEntry> Slowest,
    IReadOnlyList<DnsEncryptedRow> Encrypted);

/// <summary>Item 17: DNS at a glance. Names that failed (NXDOMAIN, SERVFAIL, REFUSED) or got no answer, slow answers, and encrypted DNS (DoT, DoH).</summary>
public static class DnsReport
{
    public const double SlowMs = 200;

    private static readonly string[] DohHosts =
    [
        "dns.google", "cloudflare-dns.com", "mozilla.cloudflare-dns.com", "one.one.one.one", "dns.quad9.net", "doh.opendns.com",
        "dns.adguard-dns.com", "doh.dns.sb", "dns.nextdns.io",
    ];

    public static DnsReportResult Build(AnalysisInput input)
    {
        var entries = DnsHistory.Build(input);
        bool Failed(DnsHistoryEntry e) => e.ResponseCode is not null and not "NOERROR";
        var times = entries.Where(e => e.ResponseMs is not null).Select(e => e.ResponseMs!.Value).OrderBy(x => x).ToList();

        var names = entries.GroupBy(e => e.Name.ToLowerInvariant()).Select(g =>
        {
            var ms = g.Where(e => e.ResponseMs is not null).Select(e => e.ResponseMs!.Value).ToList();
            return new DnsNameRow(g.Key, g.Count(), g.Count(Failed), g.Count(e => e.ResponseCode is null), ms.Count > 0 ? ms.Average() : null, ms.Count > 0 ? ms.Max() : null);
        }).ToList();

        var encrypted = new List<DnsEncryptedRow>();
        foreach (var c in input.Connections)
        {
            var bytes = c.BytesFromClient + c.BytesFromServer;
            if (AnalysisInput.RemotePort(c) == 853 && c.Transport == "tcp")
                encrypted.Add(new DnsEncryptedRow("DoT", AnalysisInput.RemoteAddress(c).ToString(), c.Key, bytes));
            else if (c.TlsServerName is { } sni && DohHosts.Contains(sni, StringComparer.OrdinalIgnoreCase))
                encrypted.Add(new DnsEncryptedRow("DoH", sni, c.Key, bytes));
        }

        return new DnsReportResult(
            entries.Count, entries.Count(e => e.ResponseCode is not null), entries.Count(Failed), entries.Count(e => e.ResponseCode is null),
            times.Count > 0 ? Percentile(times, 0.5) : null, times.Count > 0 ? Percentile(times, 0.9) : null,
            names.OrderByDescending(n => n.Queries).Take(50).ToArray(),
            names.Where(n => n.Failures > 0 || n.Unanswered > 0).OrderByDescending(n => n.Failures + n.Unanswered).Take(50).ToArray(),
            entries.Where(e => e.ResponseMs > SlowMs).OrderByDescending(e => e.ResponseMs).Take(20).ToArray(),
            encrypted);
    }

    public static double Percentile(IReadOnlyList<double> sortedAscending, double p)
    {
        if (sortedAscending.Count == 0) return 0;
        var index = (sortedAscending.Count - 1) * p;
        var low = (int)Math.Floor(index);
        var high = (int)Math.Ceiling(index);
        return sortedAscending[low] + (sortedAscending[high] - sortedAscending[low]) * (index - low);
    }
}
