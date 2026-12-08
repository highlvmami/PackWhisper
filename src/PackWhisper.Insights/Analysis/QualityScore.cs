using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <summary>One part of the score: what was measured and how many points it cost.</summary>
public sealed record QualityPart(string Id, double? Value, string Unit, double PointsLost, double MaxPoints);

/// <param name="Score">0-100, or null when there was too little to judge (fewer than <see cref="QualityScore.MinSamples"/> RTT samples).</param>
public sealed record QualityResult(int? Score, string Rating, IReadOnlyList<QualityPart> Parts, int RttSamples, long DataSegments);

/// <summary>
/// N2 — connection quality 0-100 from latency, jitter, retransmission rate and failed connections.
/// The weights are a teaching model, not a standard: latency 30, jitter 20, loss 40, failures 10.
/// </summary>
public static class QualityScore
{
    public const int MinSamples = 5;

    public static QualityResult Calculate(AnalysisInput input, string? connectionKey = null)
    {
        var tcp = input.Connections.OfType<TcpConnection>().Where(c => connectionKey is null || c.Key == connectionKey).ToList();
        var samples = tcp.SelectMany(c => c.Rtt.Samples.Select(s => s.Rtt.TotalMilliseconds)).ToList();

        // Jitter: average change between consecutive RTT samples of the same connection (RFC 3550 style, simplified).
        var jitters = new List<double>();
        foreach (var c in tcp)
        {
            var list = c.Rtt.Samples.Select(s => s.Rtt.TotalMilliseconds).ToList();
            for (var i = 1; i < list.Count; i++) jitters.Add(Math.Abs(list[i] - list[i - 1]));
        }

        var data = 0L;
        var retrans = 0L;
        foreach (var c in tcp)
        {
            foreach (var e in input.EventsByConnection[c.Key])
            {
                if (e is not TcpEvent t) continue;
                if (t.PayloadLength > 0) data++;
                if (t.Kind is NetEventKind.TcpRetransmission or NetEventKind.TcpFastRetransmission) retrans++;
            }
        }

        var failed = tcp.Count(c => !c.JoinedMidStream && (!c.HandshakeComplete || c.WasReset));
        var avg = samples.Count > 0 ? samples.Average() : (double?)null;
        var jitter = jitters.Count > 0 ? jitters.Average() : (double?)null;
        var lossRate = data > 0 ? retrans * 100.0 / data : (double?)null;
        var failRate = tcp.Count > 0 ? failed * 100.0 / tcp.Count : (double?)null;

        // Linear penalties between a "fine" and a "bad" value.
        var parts = new List<QualityPart>
        {
            Part("latency", avg, "ms", 30, 50, 300),
            Part("jitter", jitter, "ms", 20, 10, 100),
            Part("loss", lossRate, "%", 40, 0.5, 5),
            Part("failures", failRate, "%", 10, 2, 30),
        };
        if (samples.Count < MinSamples && data < 50) return new QualityResult(null, "unknown", parts, samples.Count, data);

        var score = (int)Math.Round(Math.Clamp(100 - parts.Sum(p => p.PointsLost), 0, 100));
        var rating = score >= 85 ? "excellent" : score >= 70 ? "good" : score >= 50 ? "fair" : "poor";
        return new QualityResult(score, rating, parts, samples.Count, data);
    }

    private static QualityPart Part(string id, double? value, string unit, double max, double fine, double bad)
    {
        if (value is null) return new QualityPart(id, null, unit, 0, max);
        var lost = Math.Clamp((value.Value - fine) / (bad - fine), 0, 1) * max;
        return new QualityPart(id, Math.Round(value.Value, 2), unit, Math.Round(lost, 1), max);
    }
}
