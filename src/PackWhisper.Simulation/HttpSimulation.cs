namespace PackWhisper.Simulation;

public enum HttpVersion { Http11, Http2, Http3 }

/// <param name="Resources">Files the page needs besides the HTML.</param>
/// <param name="Tls12">TLS 1.2 needs two round trips after TCP, TLS 1.3 one (QUIC has TLS 1.3 built in).</param>
/// <param name="ZeroRtt">HTTP/3 resumption: the request goes out with the very first packet.</param>
public sealed record HttpParams(
    int Resources = 20,
    int HtmlKb = 30,
    int AverageKb = 60,
    double RttMs = 60,
    double BandwidthMbps = 20,
    double LossRate = 0.01,
    bool Tls12 = false,
    bool ZeroRtt = false,
    int Http11Connections = 6,
    ulong Seed = 1)
{
    public HttpParams Normalize() => this with
    {
        Resources = Math.Clamp(Resources, 1, 80),
        HtmlKb = Math.Clamp(HtmlKb, 1, 2000),
        AverageKb = Math.Clamp(AverageKb, 1, 2000),
        RttMs = Math.Clamp(double.IsFinite(RttMs) ? RttMs : 60, 1, 1000),
        BandwidthMbps = Math.Clamp(double.IsFinite(BandwidthMbps) ? BandwidthMbps : 20, 0.5, 1000),
        LossRate = Math.Clamp(double.IsFinite(LossRate) ? LossRate : 0, 0, 0.2),
        Http11Connections = Math.Clamp(Http11Connections, 1, 12),
        Seed = Seed & Prng.SafeSeedMask,
    };
}

/// <param name="Connection">Which connection carried it (1-based); HTTP/2 and HTTP/3 always use 1.</param>
public sealed record HttpTransfer(int Id, string Name, int SizeBytes, int Connection, double RequestMs, double StartMs, double EndMs, int Stalls);

public sealed record HttpEvent(double TimeMs, string Key, IReadOnlyDictionary<string, string> Args, bool Important);

public sealed record HttpStats(double LoadMs, double HtmlDoneMs, double SetupMs, int Connections, int Stalls, double StallMs, bool Completed);

public sealed record HttpResult(HttpVersion Version, HttpParams Params, IReadOnlyList<HttpTransfer> Transfers, IReadOnlyList<HttpEvent> Events, HttpStats Stats);

/// <summary>
/// K6 — loading one page over HTTP/1.1, HTTP/2 and HTTP/3 (Kurose &amp; Ross §2.2, §2.3 and the QUIC discussion in §3.8).
/// Fluid model in 1 ms steps: the link's bandwidth is shared equally by the transfers that are sending. A response starts to
/// arrive one round trip after its request. The page is the HTML first; the other files are requested once the HTML is complete.
/// HTTP/1.1: up to N connections, one request at a time on each (no pipelining), so files wait in line.
/// HTTP/2: one TCP connection carries all files at once. A lost packet stalls the whole connection for one round trip
/// (head-of-line blocking in TCP).
/// HTTP/3: one QUIC connection; a lost packet stalls only the file it belongs to.
/// Setup: TCP 1 RTT + TLS (1 RTT for 1.3, 2 for 1.2) for HTTP/1.1 and 2; QUIC 1 RTT, or none with 0-RTT.
/// Simplification: no slow start or congestion window, no server think time, packets are 1460 bytes, a loss costs exactly one RTT.
/// Same seed: the same packets are lost in every protocol, by (file, packet number).
/// </summary>
public static class HttpSimulator
{
    private const int Packet = 1460;

    public static IReadOnlyList<HttpResult> Race(HttpParams p) => [Run(p, HttpVersion.Http11), Run(p, HttpVersion.Http2), Run(p, HttpVersion.Http3)];

    public static int SizeOf(HttpParams p, int id) =>
        id == 0 ? p.HtmlKb * 1000 : (int)(p.AverageKb * 1000 * (0.4 + 1.2 * Prng.Unit(p.Seed, 77, (ulong)id, 0)));

    private sealed class Flow
    {
        public int Id;
        public int Size;
        public double Sent;
        public int Conn;
        public double RequestMs, StartMs = -1, EndMs = -1, StallUntil;
        public int NextPacket, Stalls;
        /// <summary>The packet being sent again and how many times it was lost, so the retry gets its own luck.</summary>
        public int RetryPacket = -1, Attempt;
    }

    public static HttpResult Run(HttpParams requested, HttpVersion version)
    {
        var p = requested.Normalize();
        var rtt = p.RttMs;
        var events = new List<HttpEvent>();
        void Ev(double t, string key, bool imp, params (string, string)[] a) => events.Add(new HttpEvent(Math.Round(t, 1), key, SimArgs.Of(a), imp));

        var setup = version == HttpVersion.Http3 ? (p.ZeroRtt ? 0 : rtt) : rtt + (p.Tls12 ? 2 : 1) * rtt;
        var connCount = version == HttpVersion.Http11 ? p.Http11Connections : 1;
        Ev(0, version == HttpVersion.Http3 ? (p.ZeroRtt ? "sim.http.setup0rtt" : "sim.http.setupQuic") : "sim.http.setupTcp", true,
            ("ms", SimArgs.N(setup)), ("connections", connCount.ToString()), ("tls", p.Tls12 ? "1.2" : "1.3"));

        var flows = Enumerable.Range(0, p.Resources + 1).Select(i => new Flow { Id = i, Size = SizeOf(p, i) }).ToList();
        var bytesPerMs = p.BandwidthMbps * 125.0;
        double htmlDone = -1, stallTotal = 0;
        var stallsTotal = 0;
        var connBusyUntilStall = new double[connCount]; // HTTP/2: whole-connection stall
        var connFlow = new Flow?[connCount];
        var queue = new Queue<Flow>(flows.Skip(1));
        var done = 0;
        double t = 0;
        var limit = 120_000;

        // The HTML goes first on connection 1; its request leaves as soon as the connection is ready.
        flows[0].Conn = 1; flows[0].RequestMs = setup; flows[0].StartMs = setup + rtt;
        connFlow[0] = flows[0];
        Ev(setup, "sim.http.request", false, ("name", Name(0)), ("conn", "1"));

        for (; t < limit && done < flows.Count; t += 1)
        {
            // Start requests that are due.
            if (htmlDone >= 0 && version != HttpVersion.Http11)
            {
                foreach (var f in flows.Skip(1).Where(f => f.RequestMs == 0 && f.StartMs < 0))
                {
                    f.Conn = 1; f.RequestMs = htmlDone; f.StartMs = htmlDone + rtt;
                    Ev(htmlDone, "sim.http.request", false, ("name", Name(f.Id)), ("conn", "1"));
                }
            }
            else if (htmlDone >= 0)
            {
                for (var c = 0; c < connCount; c++)
                {
                    if (connFlow[c] is not null || queue.Count == 0) continue;
                    var f = queue.Dequeue();
                    f.Conn = c + 1; f.RequestMs = Math.Max(htmlDone, t); f.StartMs = f.RequestMs + rtt;
                    connFlow[c] = f;
                    Ev(f.RequestMs, "sim.http.request", false, ("name", Name(f.Id)), ("conn", (c + 1).ToString()));
                }
            }

            var sending = flows.Where(f => f.EndMs < 0 && f.StartMs >= 0 && t >= f.StartMs && t >= f.StallUntil
                && !(version == HttpVersion.Http2 && t < connBusyUntilStall[0])).ToList();
            if (sending.Count == 0) continue;
            var share = bytesPerMs / sending.Count;
            foreach (var f in sending)
            {
                f.Sent = Math.Min(f.Size, f.Sent + share);
                var packetsDone = (int)(f.Sent / Packet);
                var hitLoss = false;
                while (f.NextPacket < packetsDone && !hitLoss)
                {
                    var k = f.NextPacket;
                    var attempt = k == f.RetryPacket ? f.Attempt : 0;
                    if (Prng.Lost(p.Seed, 5, (ulong)f.Id * 100_000UL + (ulong)k, (ulong)attempt, p.LossRate))
                    {
                        hitLoss = true;
                        f.RetryPacket = k; f.Attempt = attempt + 1;
                        // The lost packet has to be sent again: one round trip passes before data behind it can be used.
                        f.Sent = k * (double)Packet;
                    }
                    else
                    {
                        if (k == f.RetryPacket) { f.RetryPacket = -1; f.Attempt = 0; }
                        f.NextPacket++;
                    }
                }
                if (hitLoss)
                {
                    stallsTotal++; f.Stalls++; stallTotal += rtt;
                    var until = t + rtt;
                    if (version == HttpVersion.Http2)
                    {
                        connBusyUntilStall[0] = until;
                        Ev(t, "sim.http.stallTcp", true, ("name", Name(f.Id)), ("ms", SimArgs.N(rtt)));
                    }
                    else
                    {
                        f.StallUntil = until;
                        Ev(t, version == HttpVersion.Http3 ? "sim.http.stallStream" : "sim.http.stallConn", true, ("name", Name(f.Id)), ("ms", SimArgs.N(rtt)));
                    }
                    continue;
                }
                if (f.Sent >= f.Size)
                {
                    f.EndMs = t + 1; done++;
                    Ev(f.EndMs, f.Id == 0 ? "sim.http.htmlDone" : "sim.http.fileDone", f.Id == 0, ("name", Name(f.Id)), ("ms", SimArgs.N(f.EndMs)));
                    if (f.Id == 0) htmlDone = f.EndMs;
                    if (version == HttpVersion.Http11) connFlow[f.Conn - 1] = null;
                }
            }
        }

        var completed = done == flows.Count;
        var transfers = flows.Select(f => new HttpTransfer(f.Id, Name(f.Id), f.Size, f.Conn, Math.Round(f.RequestMs, 1), Math.Round(f.StartMs, 1), Math.Round(f.EndMs < 0 ? t : f.EndMs, 1), f.Stalls)).ToList();
        var load = flows.Max(f => f.EndMs < 0 ? t : f.EndMs);
        if (completed) Ev(load, "sim.http.pageDone", true, ("ms", SimArgs.N(load)));
        return new HttpResult(version, p, transfers, events.OrderBy(e => e.TimeMs).ToList(),
            new HttpStats(Math.Round(load, 1), Math.Round(htmlDone, 1), setup, version == HttpVersion.Http11 ? connCount : 1, stallsTotal, stallTotal, completed));
    }

    private static string Name(int id) => id == 0 ? "index.html" : $"file{id}";
}
