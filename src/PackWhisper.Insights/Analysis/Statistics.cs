using PackWhisper.Core.Packets;
using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

public sealed record HierarchyNode(string Protocol, long Packets, long Bytes, IReadOnlyList<HierarchyNode> Children);

public sealed record ConversationRow(string Key, string Transport, string A, string B, long Packets, long BytesAtoB, long BytesBtoA, double Start, double DurationSeconds);

public sealed record EndpointRow(string Address, string? Name, string? Country, long Packets, long BytesSent, long BytesReceived);

public sealed record LengthBucket(string Label, int From, int To, long Packets);

public sealed record NamedCount(string Name, long Count);

public sealed record DnsStats(long Queries, long Responses, long Errors, double? AvgResponseMs, IReadOnlyList<NamedCount> TopNames, IReadOnlyList<NamedCount> ResponseCodes, IReadOnlyList<NamedCount> RecordTypes);

public sealed record HttpStats(long Requests, long Responses, IReadOnlyList<NamedCount> Methods, IReadOnlyList<NamedCount> StatusCodes, IReadOnlyList<NamedCount> Hosts);

/// <summary>P7 — the "Statistics" menu: protocol hierarchy, conversations, endpoints, packet lengths, DNS and HTTP summaries.</summary>
public static class Statistics
{
    /// <summary>Layers that make up the hierarchy path. Data and unknown payload layers are left out.</summary>
    public static IReadOnlyList<HierarchyNode> ProtocolHierarchy(AnalysisInput input)
    {
        var root = new Node("", 0, 0);
        foreach (var p in input.Packets)
        {
            var node = root;
            foreach (var layer in p.Layers.Where(l => l.ProtocolId != ProtocolIds.Data))
            {
                node = node.Child(layer.DisplayName);
                node.Packets++;
                node.Bytes += p.Raw.OriginalLength;
            }
        }
        return root.Children.Values.Select(n => n.ToRecord()).OrderByDescending(n => n.Bytes).ToArray();
    }

    public static IReadOnlyList<ConversationRow> Conversations(AnalysisInput input) =>
        input.Connections.OrderByDescending(c => c.BytesFromClient + c.BytesFromServer)
            .Select(c => new ConversationRow(c.Key, c.Transport, $"{c.Client.Address}:{c.Client.Port}", $"{c.Server.Address}:{c.Server.Port}", c.Packets,
                c.BytesFromClient, c.BytesFromServer, c.FirstSeen.ToUnixTimeMilliseconds(), (c.LastSeen - c.FirstSeen).TotalSeconds))
            .ToArray();

    public static IReadOnlyList<EndpointRow> Endpoints(AnalysisInput input)
    {
        var map = new Dictionary<System.Net.IPAddress, (long Packets, long Sent, long Received)>();
        foreach (var p in input.Packets)
        {
            var len = p.Raw.OriginalLength;
            if (p.Facts.SourceAddress is { } s) { var v = map.GetValueOrDefault(s); map[s] = (v.Packets + 1, v.Sent + len, v.Received); }
            if (p.Facts.DestinationAddress is { } d) { var v = map.GetValueOrDefault(d); map[d] = (v.Packets + 1, v.Sent, v.Received + len); }
        }
        return map.OrderByDescending(x => x.Value.Sent + x.Value.Received)
            .Select(x => new EndpointRow(x.Key.ToString(), input.NameOf(x.Key), LocalAddressPolicy.IsPrivate(x.Key) ? null : input.CountryOf(x.Key), x.Value.Packets, x.Value.Sent, x.Value.Received))
            .ToArray();
    }

    private static readonly int[] LengthEdges = [0, 20, 40, 80, 160, 320, 640, 1280, 2560, int.MaxValue];

    public static IReadOnlyList<LengthBucket> PacketLengths(AnalysisInput input)
    {
        var counts = new long[LengthEdges.Length - 1];
        foreach (var p in input.Packets)
        {
            var len = p.Raw.OriginalLength;
            for (var i = 0; i < counts.Length; i++)
                if (len >= LengthEdges[i] && len < LengthEdges[i + 1]) { counts[i]++; break; }
        }
        return counts.Select((c, i) => new LengthBucket(LengthEdges[i + 1] == int.MaxValue ? $"{LengthEdges[i]}+" : $"{LengthEdges[i]}-{LengthEdges[i + 1] - 1}", LengthEdges[i], LengthEdges[i + 1], c)).ToArray();
    }

    public static DnsStats Dns(AnalysisInput input)
    {
        long q = 0, r = 0, errors = 0;
        var times = new List<double>();
        var names = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var codes = new Dictionary<string, long>();
        var types = new Dictionary<string, long>();
        foreach (var e in input.Events)
        {
            if (e is not MessageEvent { Message: DnsMessage d } m) continue;
            if (d.IsResponse)
            {
                r++;
                if (d.ResponseCode != 0) errors++;
                codes[d.ResponseCodeName] = codes.GetValueOrDefault(d.ResponseCodeName) + 1;
                if (m.ResponseTime is { } t) times.Add(t.TotalMilliseconds);
            }
            else
            {
                q++;
                if (d.QueryName is { } n) names[n] = names.GetValueOrDefault(n) + 1;
                if (d.Questions.Count > 0) types[d.Questions[0].TypeName] = types.GetValueOrDefault(d.Questions[0].TypeName) + 1;
            }
        }
        return new DnsStats(q, r, errors, times.Count > 0 ? Math.Round(times.Average(), 2) : null, Top(names, 15), Top(codes, 10), Top(types, 10));
    }

    public static HttpStats Http(AnalysisInput input)
    {
        long req = 0, res = 0;
        var methods = new Dictionary<string, long>();
        var status = new Dictionary<string, long>();
        var hosts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in input.Events)
        {
            if (e is not MessageEvent { Message: HttpMessage h }) continue;
            if (h.IsRequest)
            {
                req++;
                var method = h.Method ?? "?";
                methods[method] = methods.GetValueOrDefault(method) + 1;
                if (h.Header("Host") is { } host) hosts[host] = hosts.GetValueOrDefault(host) + 1;
            }
            else
            {
                res++;
                var code = h.StatusCode?.ToString() ?? "?";
                status[code] = status.GetValueOrDefault(code) + 1;
            }
        }
        return new HttpStats(req, res, Top(methods, 10), Top(status, 15), Top(hosts, 15));
    }

    private static IReadOnlyList<NamedCount> Top(Dictionary<string, long> map, int n) =>
        map.OrderByDescending(x => x.Value).ThenBy(x => x.Key).Take(n).Select(x => new NamedCount(x.Key, x.Value)).ToArray();

    private sealed class Node(string name, long packets, long bytes)
    {
        public string Name { get; } = name;
        public long Packets = packets;
        public long Bytes = bytes;
        public Dictionary<string, Node> Children { get; } = new();

        public Node Child(string key)
        {
            if (!Children.TryGetValue(key, out var n)) Children[key] = n = new Node(key, 0, 0);
            return n;
        }

        public HierarchyNode ToRecord() => new(Name, Packets, Bytes, Children.Values.Select(c => c.ToRecord()).OrderByDescending(c => c.Bytes).ToArray());
    }
}
