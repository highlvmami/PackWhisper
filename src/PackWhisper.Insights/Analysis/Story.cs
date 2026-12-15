using System.Globalization;
using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <param name="Key">i18n key suffix: <c>an.story.item.{Key}</c>, a sentence with {placeholders} for <paramref name="Values"/>.</param>
/// <param name="Severity">ok, note, warning or error.</param>
public sealed record StoryItem(string Key, string Severity, IReadOnlyDictionary<string, string> Values, string? Filter = null);

public sealed record StoryResult(string Verdict, IReadOnlyList<StoryItem> Items);

/// <summary>Item 12: "What happened in this capture?" — one page in plain sentences: what is in it, who talked the most, and what looks wrong.</summary>
public static class Story
{
    private static string N(double v, string format = "0.#") => v.ToString(format, CultureInfo.InvariantCulture);

    public static StoryResult Build(AnalysisInput input)
    {
        var items = new List<StoryItem>();
        if (input.Packets.Count == 0 && input.Events.Count == 0) return new StoryResult("empty", items);

        var times = input.Packets.Select(p => p.Timestamp).ToList();
        var seconds = times.Count > 1 ? (times.Max() - times.Min()).TotalSeconds : 0;
        var bytes = input.Packets.Sum(p => (long)p.Raw.OriginalLength);
        items.Add(new("overview", "ok", new Dictionary<string, string>
        {
            ["packets"] = input.Packets.Count.ToString(CultureInfo.InvariantCulture),
            ["bytes"] = bytes.ToString(CultureInfo.InvariantCulture),
            ["seconds"] = N(seconds),
            ["connections"] = input.Connections.Count.ToString(CultureInfo.InvariantCulture),
        }));

        var total = Math.Max(1, input.Connections.Sum(c => c.BytesFromClient + c.BytesFromServer));
        var talker = input.Connections.GroupBy(c => AnalysisInput.BaseDomain(input.Host(c)))
            .Select(g => (Host: g.Key, Bytes: g.Sum(c => c.BytesFromClient + c.BytesFromServer))).OrderByDescending(x => x.Bytes).FirstOrDefault();
        if (talker.Host is not null && talker.Bytes > 0)
            items.Add(new("topTalker", "ok", new Dictionary<string, string> { ["host"] = talker.Host, ["bytes"] = talker.Bytes.ToString(CultureInfo.InvariantCulture), ["share"] = N(talker.Bytes * 100.0 / total, "0") }));

        var protocol = input.Packets.GroupBy(p => p.Protocol).Select(g => (Name: g.Key, Count: g.Count())).OrderByDescending(x => x.Count).FirstOrDefault();
        if (protocol.Name is not null)
            items.Add(new("topProtocol", "ok", new Dictionary<string, string> { ["protocol"] = protocol.Name, ["share"] = N(protocol.Count * 100.0 / Math.Max(1, input.Packets.Count), "0") }));

        var tcp = TcpDiagnosis.Build(input);
        int Rows(string key) => tcp.Count(r => r.Findings.Any(f => f.Key == key));
        var data = Math.Max(1, input.Events.OfType<TcpEvent>().Count(e => e.PayloadLength > 0));
        var retrans = input.Events.Count(e => e.Kind is NetEventKind.TcpRetransmission or NetEventKind.TcpFastRetransmission);
        if (retrans > 0)
        {
            var rate = retrans * 100.0 / data;
            items.Add(new("retransmissions", rate >= 5 ? "error" : rate >= 1 ? "warning" : "note",
                new Dictionary<string, string> { ["count"] = retrans.ToString(CultureInfo.InvariantCulture), ["rate"] = N(rate) }, "tcp.analysis.retransmission"));
        }

        if (Rows("noAnswer") > 0) items.Add(new("noAnswer", "error", new Dictionary<string, string> { ["count"] = Rows("noAnswer").ToString(CultureInfo.InvariantCulture) }));
        var resets = Rows("resetByServer") + Rows("resetByClient");
        if (resets > 0) items.Add(new("resets", "warning", new Dictionary<string, string> { ["count"] = resets.ToString(CultureInfo.InvariantCulture) }, "tcp.flags.reset"));
        if (Rows("zeroWindow") > 0) items.Add(new("zeroWindow", "warning", new Dictionary<string, string> { ["count"] = Rows("zeroWindow").ToString(CultureInfo.InvariantCulture) }));
        if (Rows("smallMss") > 0) items.Add(new("smallMss", "note", new Dictionary<string, string> { ["count"] = Rows("smallMss").ToString(CultureInfo.InvariantCulture) }));

        var rtts = input.Connections.OfType<TcpConnection>().SelectMany(c => c.Rtt.Samples.Select(s => s.Rtt.TotalMilliseconds)).OrderBy(x => x).ToList();
        if (rtts.Count >= 5)
        {
            var median = DnsReport.Percentile(rtts, 0.5);
            items.Add(new("rtt", median > 300 ? "warning" : "ok", new Dictionary<string, string> { ["median"] = N(median, "0"), ["p90"] = N(DnsReport.Percentile(rtts, 0.9), "0") }));
        }

        var dns = DnsReport.Build(input);
        if (dns.Failures > 0) items.Add(new("dnsFailures", "warning", new Dictionary<string, string> { ["count"] = dns.Failures.ToString(CultureInfo.InvariantCulture), ["name"] = dns.Problems.FirstOrDefault()?.Name ?? "" }, "dns.flags.rcode != 0"));
        if (dns.Unanswered > 0) items.Add(new("dnsUnanswered", "warning", new Dictionary<string, string> { ["count"] = dns.Unanswered.ToString(CultureInfo.InvariantCulture) }));
        if (dns.Encrypted.Count > 0) items.Add(new("encryptedDns", "note", new Dictionary<string, string> { ["kind"] = dns.Encrypted[0].Kind, ["host"] = dns.Encrypted[0].Host }));

        var tls = TlsReport.Build(input);
        if (tls.ConnectionsWithFindings > 0)
            items.Add(new("tlsProblems", tls.Rows.Any(r => r.Findings.Any(f => f.Severity == "error")) ? "error" : "warning",
                new Dictionary<string, string> { ["count"] = tls.ConnectionsWithFindings.ToString(CultureInfo.InvariantCulture) }));
        else if (tls.Rows.Count > 0)
            items.Add(new("tlsFine", "ok", new Dictionary<string, string> { ["count"] = tls.Rows.Count.ToString(CultureInfo.InvariantCulture) }));

        var plain = PlaintextWarnings.Analyze(input);
        if (plain.Count > 0) items.Add(new("plaintext", "warning", new Dictionary<string, string> { ["count"] = plain.Count.ToString(CultureInfo.InvariantCulture) }));

        var verdict = items.Any(i => i.Severity == "error") ? "problems" : items.Any(i => i.Severity == "warning") ? "attention" : "healthy";
        return new StoryResult(verdict, items.Take(1).Concat(items.Skip(1).OrderByDescending(i => i.Severity switch { "error" => 3, "warning" => 2, "note" => 1, _ => 0 })).ToArray());
    }
}
