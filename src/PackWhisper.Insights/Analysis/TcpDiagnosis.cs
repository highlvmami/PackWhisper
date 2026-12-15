using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

public sealed record TcpFinding(string Severity, string Key, string Detail, IReadOnlyList<long> Packets);

public sealed record TcpDiagnosisRow(
    string Connection, string Host, string Remote, long DataSegments, double? RttMinMs, double? RttMedianMs, double? RttMaxMs, int? Mss,
    IReadOnlyList<TcpFinding> Findings);

/// <summary>
/// Item 15: a plain-language diagnosis for every TCP connection: loss and retransmissions, receivers that cannot keep up (zero window),
/// resets, connection attempts nobody answered, a path MTU smaller than Ethernet's, and slow or jumpy round trips.
/// </summary>
public static class TcpDiagnosis
{
    public static IReadOnlyList<TcpDiagnosisRow> Build(AnalysisInput input)
    {
        var mssByConnection = new Dictionary<string, int>();
        foreach (var p in input.Packets)
        {
            if (p.Analysis.ConnectionKey is not { } key || mssByConnection.ContainsKey(key)) continue;
            var mss = FindMss(p);
            if (mss is not null) mssByConnection[key] = mss.Value;
        }

        var rows = new List<TcpDiagnosisRow>();
        foreach (var c in input.Connections.OfType<TcpConnection>())
        {
            var events = input.EventsByConnection[c.Key].ToList();
            var findings = new List<TcpFinding>();
            long data = events.OfType<TcpEvent>().Count(e => e.PayloadLength > 0);
            IReadOnlyList<long> Packets(NetEventKind kind) => events.Where(e => e.Kind == kind).SelectMany(e => e.PacketNumbers).Take(5).ToArray();
            int Count(NetEventKind kind) => events.Count(e => e.Kind == kind);

            var retrans = Count(NetEventKind.TcpRetransmission) + Count(NetEventKind.TcpFastRetransmission);
            if (retrans >= 3 && data > 0)
            {
                var rate = retrans * 100.0 / data;
                if (rate >= 2) findings.Add(new(rate >= 10 ? "error" : "warning", "loss", $"{retrans} / {data} ({rate:0.#}%)",
                    Packets(NetEventKind.TcpRetransmission).Concat(Packets(NetEventKind.TcpFastRetransmission)).Take(5).ToArray()));
            }

            if (Count(NetEventKind.TcpDuplicateAck) >= 3) findings.Add(new("note", "dupAcks", Count(NetEventKind.TcpDuplicateAck).ToString(), Packets(NetEventKind.TcpDuplicateAck)));
            if (Count(NetEventKind.TcpOutOfOrder) >= 3) findings.Add(new("note", "reordering", Count(NetEventKind.TcpOutOfOrder).ToString(), Packets(NetEventKind.TcpOutOfOrder)));
            if (Count(NetEventKind.TcpZeroWindow) > 0) findings.Add(new("warning", "zeroWindow", Count(NetEventKind.TcpZeroWindow).ToString(), Packets(NetEventKind.TcpZeroWindow)));
            if (Count(NetEventKind.TcpReset) > 0)
            {
                var firstReset = events.OfType<TcpEvent>().First(e => e.Kind == NetEventKind.TcpReset);
                findings.Add(new("warning", firstReset.FromClient ? "resetByClient" : "resetByServer", Count(NetEventKind.TcpReset).ToString(), Packets(NetEventKind.TcpReset)));
            }

            var syns = Count(NetEventKind.TcpSyn);
            if (syns >= 2 && Count(NetEventKind.TcpSynAck) == 0) findings.Add(new("error", "noAnswer", syns.ToString(), Packets(NetEventKind.TcpSyn)));
            else if (syns >= 2) findings.Add(new("note", "synRetry", syns.ToString(), Packets(NetEventKind.TcpSyn)));

            int? mssValue = mssByConnection.TryGetValue(c.Key, out var m) ? m : null;
            if (mssValue is > 0 and < 1400) findings.Add(new("note", "smallMss", mssValue.ToString()!, []));

            var rtt = c.Rtt.Samples.Select(s => s.Rtt.TotalMilliseconds).OrderBy(x => x).ToList();
            double? min = null, median = null, max = null;
            if (rtt.Count > 0)
            {
                min = rtt[0];
                max = rtt[^1];
                median = DnsReport.Percentile(rtt, 0.5);
                if (rtt.Count >= 5 && median > 300) findings.Add(new("note", "highRtt", $"{median:0} ms", []));
                if (rtt.Count >= 5 && max > Math.Max(5 * median.Value, 100)) findings.Add(new("note", "jitter", $"{max:0} ms / {median:0} ms", []));
            }

            if (findings.Count == 0 && data == 0 && syns == 0) continue;
            rows.Add(new TcpDiagnosisRow(c.Key, input.Host(c), $"{AnalysisInput.RemoteAddress(c)}:{AnalysisInput.RemotePort(c)}", data, min, median, max, mssValue, findings));
        }

        string[] order = ["error", "warning", "note", "chat"];
        return rows.OrderBy(r => r.Findings.Count == 0 ? 9 : r.Findings.Min(f => Array.IndexOf(order, f.Severity)))
            .ThenByDescending(r => r.Findings.Count).ThenByDescending(r => r.DataSegments).ToArray();
    }

    private static int? FindMss(PackWhisper.Core.Packets.PacketInfo p)
    {
        foreach (var layer in p.Layers)
        {
            if (layer.ProtocolId != ProtocolIds.Tcp) continue;
            foreach (var f in layer.Fields)
            foreach (var child in f.Children ?? [])
                if (child.Key == "tcp.option.mss" && int.TryParse(child.Value.Replace("MSS ", ""), out var mss)) return mss;
        }

        return null;
    }
}
