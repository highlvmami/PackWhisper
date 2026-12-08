using System.Net;
using System.Net.Sockets;

namespace PackWhisper.Tools.Net;

/// <summary>Sends a DNS query to one server. Injectable so tests never touch the network.</summary>
public interface IDnsTransport
{
    Task<byte[]?> QueryAsync(IPAddress server, byte[] query, bool tcp, int timeoutMs, CancellationToken ct);
}

public sealed class UdpTcpDnsTransport : IDnsTransport
{
    public async Task<byte[]?> QueryAsync(IPAddress server, byte[] query, bool tcp, int timeoutMs, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            if (!tcp)
            {
                using var udp = new UdpClient(server.AddressFamily);
                await udp.SendAsync(query, new IPEndPoint(server, 53), cts.Token);
                return (await udp.ReceiveAsync(cts.Token)).Buffer;
            }
            using var c = new TcpClient(server.AddressFamily);
            await c.ConnectAsync(server, 53, cts.Token);
            var s = c.GetStream();
            await s.WriteAsync(new[] { (byte)(query.Length >> 8), (byte)query.Length }, cts.Token);
            await s.WriteAsync(query, cts.Token);
            var lenBuf = new byte[2];
            await s.ReadExactlyAsync(lenBuf, cts.Token);
            var buf = new byte[(lenBuf[0] << 8) | lenBuf[1]];
            await s.ReadExactlyAsync(buf, cts.Token);
            return buf;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }
}

public sealed record DnsStep(int Index, string Server, string ServerName, string Transport, string QueryName, string QueryType,
    string Outcome, IReadOnlyList<DnsRecord> Answers, IReadOnlyList<DnsRecord> Authority, IReadOnlyList<DnsRecord> Additional, int Rcode);
public sealed record DnsTrace(string Name, string Type, IReadOnlyList<DnsStep> Steps, IReadOnlyList<DnsRecord> Final, string Result, string? ErrorKey);

/// <summary>J3: resolves iteratively from the root servers and records every question and answer, so the learner sees each referral.</summary>
public sealed class DnsResolver(IDnsTransport transport, IReadOnlyList<(string Name, IPAddress Address)>? roots = null, int timeoutMs = 3000)
{
    public const int MaxQueries = 12;

    public static readonly IReadOnlyList<(string, IPAddress)> RootHints = new (string, string)[]
    {
        ("a.root-servers.net", "198.41.0.4"), ("b.root-servers.net", "170.247.170.2"), ("c.root-servers.net", "192.33.4.12"),
        ("d.root-servers.net", "199.7.91.13"), ("e.root-servers.net", "192.203.230.10"), ("f.root-servers.net", "192.5.5.241"),
        ("g.root-servers.net", "192.112.36.4"), ("h.root-servers.net", "198.97.190.53"), ("i.root-servers.net", "192.36.148.17"),
        ("j.root-servers.net", "192.58.128.30"), ("k.root-servers.net", "193.0.14.129"), ("l.root-servers.net", "199.7.83.42"),
        ("m.root-servers.net", "202.12.27.33"),
    }.Select(r => (r.Item1, IPAddress.Parse(r.Item2))).ToList();

    /// <summary>Referral addresses must be public: a hostile zone must not make this tool probe the local network.</summary>
    public static bool IsSafeServer(IPAddress ip) => IpInfo.Classify(ip) is "public" or "documentation";

    public async Task<DnsTrace> ResolveAsync(string name, string type, CancellationToken ct, Action<DnsStep>? onStep = null)
    {
        name = name.Trim().TrimEnd('.').ToLowerInvariant();
        type = type.ToUpperInvariant();
        if (name.Length is 0 or > 253 || !DnsWire.Types.ContainsKey(type))
            return new DnsTrace(name, type, [], [], "error", "tools.dns.errors.input");
        var steps = new List<DnsStep>();
        var servers = (roots ?? RootHints).ToList();
        var rnd = new Random(name.GetHashCode());
        var queryName = name;
        var cnames = 0;
        var tried = new HashSet<string>();
        while (steps.Count < MaxQueries)
        {
            var candidates = servers.Where(s => !tried.Contains($"{s.Address}|{queryName}|{type}")).ToList();
            if (candidates.Count == 0) break;
            var server = candidates[rnd.Next(candidates.Count)];
            tried.Add($"{server.Address}|{queryName}|{type}");
            var id = rnd.Next(1, 65535);
            var query = DnsWire.BuildQuery(id, queryName, type);
            var tcp = false;
            var raw = await transport.QueryAsync(server.Address, query, false, timeoutMs, ct);
            var msg = raw == null ? null : DnsWire.Parse(raw);
            if (msg is { Truncated: true } && steps.Count < MaxQueries)
            {
                Record(steps, onStep, server, "udp", queryName, type, "truncated", msg);
                tcp = true;
                raw = await transport.QueryAsync(server.Address, query, true, timeoutMs, ct);
                msg = raw == null ? null : DnsWire.Parse(raw);
            }
            if (msg == null || msg.Id != id || !msg.Response)
            {
                Record(steps, onStep, server, tcp ? "tcp" : "udp", queryName, type, "timeout", null);
                servers = servers.Where(s => !s.Address.Equals(server.Address)).ToList();
                if (servers.Count == 0) break;
                continue;
            }
            var wanted = msg.Answers.Where(a => a.Type == type && a.Name.Equals(queryName, StringComparison.OrdinalIgnoreCase)).ToList();
            var cname = msg.Answers.FirstOrDefault(a => a.Type == "CNAME" && a.Name.Equals(queryName, StringComparison.OrdinalIgnoreCase));
            if (wanted.Count > 0)
            {
                Record(steps, onStep, server, tcp ? "tcp" : "udp", queryName, type, "answer", msg);
                return new DnsTrace(name, type, steps, msg.Answers, "answer", null);
            }
            if (cname != null && type != "CNAME" && ++cnames <= 5)
            {
                Record(steps, onStep, server, tcp ? "tcp" : "udp", queryName, type, "cname", msg);
                queryName = cname.Data.TrimEnd('.').ToLowerInvariant();
                servers = (roots ?? RootHints).ToList();
                continue;
            }
            if (msg.Rcode == 3)
            {
                Record(steps, onStep, server, tcp ? "tcp" : "udp", queryName, type, "nxdomain", msg);
                return new DnsTrace(name, type, steps, [], "nxdomain", null);
            }
            var ns = msg.Authority.Where(a => a.Type == "NS").ToList();
            if (ns.Count == 0)
            {
                Record(steps, onStep, server, tcp ? "tcp" : "udp", queryName, type, "nodata", msg);
                return new DnsTrace(name, type, steps, [], "nodata", null);
            }
            Record(steps, onStep, server, tcp ? "tcp" : "udp", queryName, type, "referral", msg);
            var next = new List<(string, IPAddress)>();
            foreach (var n in ns)
                foreach (var g in msg.Additional.Where(a => a.Type == "A" && a.Name.Equals(n.Data, StringComparison.OrdinalIgnoreCase)))
                    if (IPAddress.TryParse(g.Data, out var ip) && IsSafeServer(ip)) next.Add((n.Data, ip));
            if (next.Count == 0)
                return new DnsTrace(name, type, steps, [], "error", "tools.dns.errors.noGlue");
            servers = next;
        }
        return new DnsTrace(name, type, steps, [], "error", "tools.dns.errors.tooMany");
    }

    private static void Record(List<DnsStep> steps, Action<DnsStep>? on, (string Name, IPAddress Address) s, string transport, string qn, string qt, string outcome, DnsMessage? m)
    {
        var step = new DnsStep(steps.Count + 1, s.Address.ToString(), s.Name, transport, qn, qt, outcome,
            m?.Answers ?? [], m?.Authority ?? [], m?.Additional ?? [], m?.Rcode ?? 0);
        steps.Add(step);
        on?.Invoke(step);
    }
}
