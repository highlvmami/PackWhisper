using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

public sealed record DnsHistoryEntry(
    double Time, string Name, string Type, string? ResponseCode, double? ResponseMs, IReadOnlyList<string> Answers,
    string App, long QueryPacket, long? ResponsePacket);

/// <summary>F4: searchable DNS history, one row per query with its answer when one was seen.</summary>
public static class DnsHistory
{
    public static IReadOnlyList<DnsHistoryEntry> Build(AnalysisInput input, string? search = null, string? app = null)
    {
        var rows = new List<DnsHistoryEntry>();
        var pending = new Dictionary<long, (MessageEvent Event, DnsMessage Message)>();
        var answered = new HashSet<long>();
        var responses = new List<(MessageEvent Event, DnsMessage Message)>();

        foreach (var e in input.Events)
        {
            if (e is not MessageEvent { Message: DnsMessage dns } m) continue;
            if (dns.IsResponse) responses.Add((m, dns));
            else if (m.PacketNumbers.Count > 0) pending[m.PacketNumbers[0]] = (m, dns);
        }

        var appOf = input.Connections.ToDictionary(c => c.Key, c => AnalysisInput.AppName(c));
        string AppFor(NetEvent e) => e.Process?.Name ?? (e.Connection is not null && appOf.TryGetValue(e.Connection.ToString(), out var a) ? a : "");

        foreach (var (m, dns) in responses)
        {
            var q = m.RequestPacket is { } rp && pending.TryGetValue(rp, out var found) ? found : default;
            if (q.Event is not null) answered.Add(m.RequestPacket!.Value);
            var time = (q.Event ?? m).Timestamp.ToUnixTimeMilliseconds();
            rows.Add(new DnsHistoryEntry(time, dns.QueryName ?? "", dns.Questions.Count > 0 ? dns.Questions[0].TypeName : "", dns.ResponseCodeName,
                m.ResponseTime?.TotalMilliseconds, dns.Answers.Select(a => $"{a.TypeName} {a.Data}").ToArray(),
                q.Event is not null ? AppFor(q.Event) : AppFor(m), m.RequestPacket ?? (m.PacketNumbers.Count > 0 ? m.PacketNumbers[0] : 0),
                m.PacketNumbers.Count > 0 ? m.PacketNumbers[0] : null));
        }
        foreach (var (number, (m, dns)) in pending)
        {
            if (answered.Contains(number)) continue;
            rows.Add(new DnsHistoryEntry(m.Timestamp.ToUnixTimeMilliseconds(), dns.QueryName ?? "", dns.Questions.Count > 0 ? dns.Questions[0].TypeName : "",
                null, null, [], AppFor(m), number, null));
        }

        IEnumerable<DnsHistoryEntry> result = rows;
        if (!string.IsNullOrWhiteSpace(search))
            result = result.Where(r => r.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || r.Answers.Any(a => a.Contains(search, StringComparison.OrdinalIgnoreCase)));
        if (app is not null) result = result.Where(r => r.App.Equals(app, StringComparison.OrdinalIgnoreCase));
        return result.OrderBy(r => r.Time).ToArray();
    }
}
