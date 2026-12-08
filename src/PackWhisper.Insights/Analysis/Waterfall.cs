using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <summary>A phase of a connection: start offset and duration in ms from the first packet of the visit.</summary>
public sealed record WaterfallPhase(string Id, double StartMs, double DurationMs, bool Estimated);

public sealed record WaterfallRow(string Label, string? Connection, string App, IReadOnlyList<WaterfallPhase> Phases);

/// <param name="SlowestPhase">Id of the phase that took longest (dns, tcp, tls, ttfb, transfer), or null.</param>
public sealed record WaterfallResult(string Site, double TotalMs, IReadOnlyList<WaterfallRow> Rows, string? SlowestPhase, double SlowestMs);

/// <summary>
/// F5 — "why is this site slow?": for the connections to one site, how long DNS, the TCP handshake, the TLS handshake,
/// the wait for the first byte (TTFB) and the transfer took.
/// Plain HTTP gives an exact TTFB (request → response). Over TLS the request is encrypted, so TTFB is estimated as
/// "first data the client sent after the handshake → first data the server sent back" and marked as estimated.
/// </summary>
public static class Waterfall
{
    public static IReadOnlyList<string> Sites(AnalysisInput input) =>
        // Only sites that were really reached (a finished handshake): a port scan target has nothing to show.
        input.Connections.OfType<TcpConnection>().Where(SuspiciousTraffic.Established)
            .GroupBy(c => AnalysisInput.BaseDomain(input.Host(c)))
            .OrderByDescending(g => g.Sum(c => c.BytesFromClient + c.BytesFromServer)).Select(g => g.Key).ToArray();

    public static WaterfallResult? Build(AnalysisInput input, string site)
    {
        var connections = input.Connections.OfType<TcpConnection>()
            .Where(c => AnalysisInput.BaseDomain(input.Host(c)).Equals(site, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.FirstSeen).ToList();
        if (connections.Count == 0) return null;

        // DNS lookups of this site.
        var dns = new List<(DateTimeOffset At, double Ms)>();
        foreach (var e in input.Events)
        {
            if (e is MessageEvent { Message: DnsMessage { IsResponse: true } d } m && m.ResponseTime is { } rt
                && d.QueryName is { } name && AnalysisInput.BaseDomain(name.TrimEnd('.')).Equals(site, StringComparison.OrdinalIgnoreCase))
                dns.Add((m.Timestamp - rt, rt.TotalMilliseconds));
        }

        var t0 = connections[0].FirstSeen;
        if (dns.Count > 0 && dns.Min(d => d.At) < t0) t0 = dns.Min(d => d.At);
        double Ms(DateTimeOffset t) => (t - t0).TotalMilliseconds;

        var rows = new List<WaterfallRow>();
        if (dns.Count > 0)
        {
            var first = dns.OrderBy(d => d.At).First();
            rows.Add(new WaterfallRow(site, null, "", [new WaterfallPhase("dns", Ms(first.At), first.Ms, false)]));
        }

        foreach (var c in connections.Take(60))
        {
            var phases = new List<WaterfallPhase>();
            var events = input.EventsByConnection[c.Key].OrderBy(e => e.Sequence).ToList();
            var syn = events.FirstOrDefault(e => e.Kind == NetEventKind.TcpSyn);
            var done = events.FirstOrDefault(e => e.Kind == NetEventKind.TcpHandshakeComplete);
            var start = syn?.Timestamp ?? c.FirstSeen;
            var cursor = start;
            if (syn is not null && done is not null)
            {
                phases.Add(new WaterfallPhase("tcp", Ms(start), (done.Timestamp - start).TotalMilliseconds, false));
                cursor = done.Timestamp;
            }

            var hello = events.FirstOrDefault(e => e.Kind == NetEventKind.TlsClientHello);
            var serverHello = events.FirstOrDefault(e => e.Kind == NetEventKind.TlsServerHello);
            if (hello is not null && serverHello is not null && serverHello.Timestamp >= hello.Timestamp)
            {
                // The handshake ends a little after the ServerHello (client Finished); one more flight is not visible, hence estimated.
                phases.Add(new WaterfallPhase("tls", Ms(hello.Timestamp), (serverHello.Timestamp - hello.Timestamp).TotalMilliseconds, true));
                cursor = serverHello.Timestamp;
            }

            var request = events.FirstOrDefault(e => e is MessageEvent { Message: HttpMessage { IsRequest: true } });
            var response = events.FirstOrDefault(e => e is MessageEvent { Message: HttpMessage { IsRequest: false } });
            DateTimeOffset? firstByte = null;
            if (request is not null && response is not null && response.Timestamp >= request.Timestamp)
            {
                phases.Add(new WaterfallPhase("ttfb", Ms(request.Timestamp), (response.Timestamp - request.Timestamp).TotalMilliseconds, false));
                firstByte = response.Timestamp;
            }
            else
            {
                var up = events.OfType<TcpEvent>().FirstOrDefault(t => t.FromClient && t.PayloadLength > 0 && t.Timestamp > cursor);
                var down = up is null ? null : events.OfType<TcpEvent>().FirstOrDefault(t => !t.FromClient && t.PayloadLength > 0 && t.Timestamp > up.Timestamp);
                if (up is not null && down is not null)
                {
                    phases.Add(new WaterfallPhase("ttfb", Ms(up.Timestamp), (down.Timestamp - up.Timestamp).TotalMilliseconds, true));
                    firstByte = down.Timestamp;
                }
            }

            if (firstByte is { } fb)
            {
                var lastData = events.OfType<TcpEvent>().Where(t => !t.FromClient && t.PayloadLength > 0).Select(t => t.Timestamp).DefaultIfEmpty(fb).Max();
                if (lastData > fb) phases.Add(new WaterfallPhase("transfer", Ms(fb), (lastData - fb).TotalMilliseconds, false));
            }

            if (phases.Count > 0) rows.Add(new WaterfallRow($"{input.Host(c)}:{c.Server.Port}", c.Key, AnalysisInput.AppName(c), phases));
        }

        var all = rows.SelectMany(r => r.Phases).ToList();
        var totals = all.GroupBy(p => p.Id).Select(g => (Id: g.Key, Ms: g.Max(p => p.DurationMs))).OrderByDescending(x => x.Ms).ToList();
        var total = all.Count == 0 ? 0 : all.Max(p => p.StartMs + p.DurationMs);
        return new WaterfallResult(site, total, rows, totals.Count > 0 ? totals[0].Id : null, totals.Count > 0 ? totals[0].Ms : 0);
    }
}
