using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

public sealed record TimelineBucket(int Packets, long Bytes, int Dns, int NewConnections, int Tls, int Http, int Problems);

public sealed record TimelineMark(double Time, string Kind, string Summary, long Packet, bool Problem);

public sealed record TimelineResult(double StartMs, double EndMs, double BucketMs, IReadOnlyList<TimelineBucket> Buckets, IReadOnlyList<TimelineMark> Marks);

/// <summary>Item 13: the capture along the time axis. Traffic per time slice, the moments when something started (DNS, connections, TLS, HTTP) and the moments when something went wrong.</summary>
public static class Timeline
{
    private static readonly HashSet<NetEventKind> ProblemKinds =
    [
        NetEventKind.TcpRetransmission, NetEventKind.TcpFastRetransmission, NetEventKind.TcpOutOfOrder, NetEventKind.TcpZeroWindow,
        NetEventKind.TcpReset, NetEventKind.IcmpDestinationUnreachable, NetEventKind.IcmpTimeExceeded, NetEventKind.SuspiciousActivity,
    ];

    public const int MaxMarks = 300;

    public static TimelineResult Build(AnalysisInput input, int buckets = 60)
    {
        buckets = Math.Clamp(buckets, 5, 240);
        var times = input.Packets.Select(p => p.Timestamp.ToUnixTimeMilliseconds()).Concat(input.Events.Select(e => e.Timestamp.ToUnixTimeMilliseconds())).ToList();
        if (times.Count == 0) return new TimelineResult(0, 0, 1, [], []);
        double start = times.Min();
        double end = Math.Max(times.Max(), start + 1);
        var width = (end - start) / buckets;
        int Slot(long ms) => Math.Min(buckets - 1, (int)((ms - start) / width));

        var packets = new int[buckets];
        var bytes = new long[buckets];
        foreach (var p in input.Packets)
        {
            var i = Slot(p.Timestamp.ToUnixTimeMilliseconds());
            packets[i]++;
            bytes[i] += p.Raw.OriginalLength;
        }

        var dns = new int[buckets];
        var connections = new int[buckets];
        var tls = new int[buckets];
        var http = new int[buckets];
        var problems = new int[buckets];
        var marks = new List<TimelineMark>();
        foreach (var e in input.Events)
        {
            var i = Slot(e.Timestamp.ToUnixTimeMilliseconds());
            var problem = ProblemKinds.Contains(e.Kind);
            switch (e.Kind)
            {
                case NetEventKind.DnsQuery: dns[i]++; break;
                case NetEventKind.TcpSyn: connections[i]++; break;
                case NetEventKind.TlsClientHello: tls[i]++; break;
                case NetEventKind.HttpRequest: http[i]++; break;
            }

            if (problem) problems[i]++;
            var notable = problem || e.Kind is NetEventKind.TlsClientHello or NetEventKind.HttpRequest or NetEventKind.DnsQuery or NetEventKind.TcpHandshakeComplete or NetEventKind.TcpConnectionClosed;
            if (notable) marks.Add(new TimelineMark(e.Timestamp.ToUnixTimeMilliseconds(), e.Kind.ToString(), e.Summary, e.PacketNumbers.Count > 0 ? e.PacketNumbers[0] : 0, problem));
        }

        // Problems always stay; the rest is thinned out evenly so the list never explodes.
        var keep = marks.Where(m => m.Problem).Take(MaxMarks / 2).ToList();
        var rest = marks.Where(m => !m.Problem).ToList();
        var budget = MaxMarks - keep.Count;
        if (rest.Count > budget && budget > 0) rest = Enumerable.Range(0, budget).Select(k => rest[(int)((long)k * rest.Count / budget)]).ToList();
        keep.AddRange(rest.Take(Math.Max(0, budget)));

        var list = Enumerable.Range(0, buckets).Select(i => new TimelineBucket(packets[i], bytes[i], dns[i], connections[i], tls[i], http[i], problems[i])).ToArray();
        return new TimelineResult(start, end, width, list, keep.OrderBy(m => m.Time).ToArray());
    }
}
