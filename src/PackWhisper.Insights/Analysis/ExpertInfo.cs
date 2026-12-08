using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <param name="Severity">error, warning, note or chat (Wireshark's levels).</param>
/// <param name="Group">Sequence, Response, Protocol, Connection.</param>
/// <param name="Key">i18n key suffix: <c>expert.item.{Key}</c>.</param>
public sealed record ExpertItem(string Severity, string Group, string Key, long Packet, string? Connection, double Time, string Detail);

public sealed record ExpertCount(string Severity, string Group, string Key, int Count);

public sealed record ExpertReport(IReadOnlyList<ExpertCount> Counts, IReadOnlyList<ExpertItem> Items, bool Truncated);

/// <summary>P8 — expert information: everything the analysis found worth a look, grouped by severity like Wireshark's "Expert Info".</summary>
public static class ExpertInfo
{
    public const int MaxItems = 5000;
    private static readonly string[] Order = ["error", "warning", "note", "chat"];

    public static ExpertReport Build(AnalysisInput input, string? severity = null)
    {
        var items = new List<ExpertItem>();
        foreach (var e in input.Events)
        {
            var found = Classify(e);
            if (found is not { } f) continue;
            items.Add(new ExpertItem(f.Severity, f.Group, f.Key, e.PacketNumbers.Count > 0 ? e.PacketNumbers[0] : 0,
                e.Connection?.ToString(), e.Timestamp.ToUnixTimeMilliseconds(), f.Detail));
        }
        foreach (var p in input.Packets)
        {
            foreach (var note in p.Analysis.Notes)
            {
                var key = note.Split('#')[0];
                if (key == "tcp.lostSegment")
                    items.Add(new ExpertItem("warning", "Sequence", "lostSegment", p.Number, p.Analysis.ConnectionKey, p.Timestamp.ToUnixTimeMilliseconds(), ""));
                else if (key == "tcp.keepAlive")
                    items.Add(new ExpertItem("chat", "Sequence", "keepAlive", p.Number, p.Analysis.ConnectionKey, p.Timestamp.ToUnixTimeMilliseconds(), ""));
            }
        }

        var counts = items.GroupBy(i => (i.Severity, i.Group, i.Key))
            .Select(g => new ExpertCount(g.Key.Severity, g.Key.Group, g.Key.Key, g.Count()))
            .OrderBy(c => Array.IndexOf(Order, c.Severity)).ThenByDescending(c => c.Count).ToArray();

        IEnumerable<ExpertItem> list = items;
        if (severity is not null) list = list.Where(i => i.Severity == severity);
        var ordered = list.OrderBy(i => Array.IndexOf(Order, i.Severity)).ThenBy(i => i.Packet).ToList();
        return new ExpertReport(counts, ordered.Take(MaxItems).ToArray(), ordered.Count > MaxItems);
    }

    private static (string Severity, string Group, string Key, string Detail)? Classify(NetEvent e) => e.Kind switch
    {
        NetEventKind.TcpRetransmission => ("warning", "Sequence", "retransmission", ""),
        NetEventKind.TcpFastRetransmission => ("note", "Sequence", "fastRetransmission", ""),
        NetEventKind.TcpDuplicateAck => ("note", "Sequence", "dupAck", ""),
        NetEventKind.TcpOutOfOrder => ("warning", "Sequence", "outOfOrder", ""),
        NetEventKind.TcpZeroWindow => ("warning", "Sequence", "zeroWindow", ""),
        NetEventKind.TcpWindowUpdate => ("chat", "Sequence", "windowUpdate", ""),
        NetEventKind.TcpReset => ("warning", "Sequence", "reset", ""),
        NetEventKind.TcpSyn => ("chat", "Sequence", "syn", ""),
        NetEventKind.TcpHandshakeComplete => ("chat", "Sequence", "handshake", ""),
        NetEventKind.TcpFin => ("chat", "Sequence", "fin", ""),
        NetEventKind.IcmpDestinationUnreachable => ("warning", "Response", "icmpUnreachable", ""),
        NetEventKind.IcmpTimeExceeded => ("chat", "Response", "icmpTimeExceeded", ""),
        NetEventKind.DnsResponse when e is MessageEvent { Message: DnsMessage d } => d.ResponseCode switch
        {
            0 => null,
            3 => ("note", "Response", "dnsNxdomain", d.QueryName ?? ""),
            _ => ("warning", "Response", "dnsError", $"{d.ResponseCodeName} {d.QueryName}"),
        },
        NetEventKind.HttpResponse when e is MessageEvent { Message: HttpMessage { StatusCode: { } code } } =>
            code >= 500 ? ("warning", "Response", "http5xx", code.ToString())
            : code >= 400 ? ("note", "Response", "http4xx", code.ToString())
            : null,
        NetEventKind.ArpReply when e is MessageEvent { Message: ArpMessage { IsGratuitous: true } } => ("chat", "Protocol", "arpGratuitous", ""),
        _ => null,
    };
}
