using System.Text;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Tracking;
using PackWhisper.Dissectors;
using PackWhisper.Insights.Analysis;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Insights.Tests;

/// <summary>Runs hand-built conversations through dissectors and tracking, then checks the analyses (F, N, P6-P8).</summary>
public class InsightsTests
{
    private const string Client = "192.168.1.20", Server = "93.184.216.34";

    internal sealed class Script
    {
        private readonly DissectionPipeline _pipeline = new(BuiltInDissectors.Create());
        private readonly NetEventEngine _engine = new(Guid.NewGuid(), streamAnalyzers: BuiltInDissectors.CreateStreamAnalyzers());
        private long _number;
        public List<NetEvent> Events { get; } = [];
        public List<PacketInfo> Packets { get; } = [];

        public void Send(byte[] frame, double ms)
        {
            var packet = _pipeline.Decode(RawAt(frame, ms), ++_number);
            Packets.Add(packet);
            Events.AddRange(_engine.Process(packet));
        }

        public void C(ushort cport, ushort sport, uint seq, uint ack, byte flags, double ms, byte[]? data = null) =>
            Send(Ipv4Tcp(Client, Server, cport, sport, seq, ack, flags, data), ms);

        public void S(ushort cport, ushort sport, uint seq, uint ack, byte flags, double ms, byte[]? data = null) =>
            Send(Ipv4Tcp(Server, Client, sport, cport, seq, ack, flags, data), ms);

        public void Handshake(ushort cport, ushort sport, double ms)
        {
            C(cport, sport, 1000, 0, Syn, ms);
            S(cport, sport, 5000, 1001, Syn | Ack, ms + 20);
            C(cport, sport, 1001, 5001, Ack, ms + 21);
        }

        public AnalysisInput Input(Func<System.Net.IPAddress, string?>? name = null) => new()
        {
            Connections = _engine.Connections,
            Events = Events,
            Packets = Packets,
            NameOf = name ?? (ip => _engine.Names.Lookup(ip)),
            CountryOf = ip => ip.ToString() == Server ? "US" : null,
        };
    }

    private static byte[] Text(string s) => Encoding.ASCII.GetBytes(s);

    private static Script HttpVisit()
    {
        var s = new Script();
        s.Send(Ethernet(0x0800, Ipv4(Client, "8.8.8.8", 17, Udp(53000, 53, ProtocolPayloads.DnsQuery(7, "www.example.com")))), 0);
        s.Send(Ethernet(0x0800, Ipv4("8.8.8.8", Client, 17, Udp(53, 53000, ProtocolPayloads.DnsResponse(7, "www.example.com", 0, null, Server)))), 30);
        s.Handshake(50000, 80, 40);
        s.C(50000, 80, 1001, 5001, Psh | Ack, 70, Text("POST /login HTTP/1.1\r\nHost: www.example.com\r\nContent-Length: 3\r\n\r\nabc"));
        s.S(50000, 80, 5001, 1058, Psh | Ack, 170, Text("HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\nhello"));
        s.S(50000, 80, 5058, 1058, Ack, 300, Text("more-data"));
        return s;
    }

    [Fact]
    public void Talk_report_groups_by_application_and_remote_domain()
    {
        var input = HttpVisit().Input();
        var report = TalkReport.WhoTalks(input);
        var app = Assert.Single(report, a => a.Connections > 0 && a.Remotes.Any(r => r.Host == "example.com"));
        var remote = app.Remotes.Single(r => r.Host == "example.com");
        Assert.Equal("US", remote.Country);
        Assert.True(remote.BytesSent > 0 && remote.BytesReceived > 0);
        Assert.Contains("US", app.Countries);
        Assert.NotEmpty(TalkReport.TopApps(input));
        Assert.Empty(TalkReport.TopApps(input, fromMs: DateTimeOffset.UnixEpoch.AddYears(80).ToUnixTimeMilliseconds()));
    }

    [Fact]
    public void Dns_history_pairs_queries_with_answers_and_filters()
    {
        var input = HttpVisit().Input();
        var row = Assert.Single(DnsHistory.Build(input));
        Assert.Equal("www.example.com", row.Name);
        Assert.Equal("NOERROR", row.ResponseCode);
        Assert.Contains(row.Answers, a => a.Contains(Server));
        Assert.True(row.ResponseMs is > 25 and < 35);
        Assert.Single(DnsHistory.Build(input, "EXAMPLE"));
        Assert.Empty(DnsHistory.Build(input, "nothing"));
    }

    [Fact]
    public void Waterfall_splits_a_plain_http_visit_into_phases()
    {
        var input = HttpVisit().Input();
        Assert.Contains("example.com", Waterfall.Sites(input));
        var result = Waterfall.Build(input, "example.com");
        Assert.NotNull(result);
        var dns = result!.Rows[0].Phases.Single();
        Assert.Equal("dns", dns.Id);
        var phases = result.Rows[1].Phases.ToDictionary(p => p.Id);
        Assert.InRange(phases["tcp"].DurationMs, 20, 22);
        Assert.False(phases["ttfb"].Estimated);
        Assert.InRange(phases["ttfb"].DurationMs, 99, 101);
        Assert.True(phases["transfer"].DurationMs > 100);
        Assert.NotNull(result.SlowestPhase);
        Assert.Null(Waterfall.Build(input, "unknown.example"));
    }

    [Fact]
    public void Plaintext_warning_marks_a_post()
    {
        var warnings = PlaintextWarnings.Analyze(HttpVisit().Input());
        var w = Assert.Single(warnings, x => x.Kind == "http");
        Assert.Equal("POST", w.Method);
        Assert.True(w.IsForm);
        Assert.Equal("www.example.com", w.Host);
    }

    [Fact]
    public void Port_scan_is_reported_once_with_the_number_of_ports()
    {
        var s = new Script();
        for (ushort i = 0; i < 25; i++) s.C((ushort)(40000 + i), (ushort)(1000 + i), 1000, 0, Syn, i * 100);
        var findings = SuspiciousTraffic.Analyze(s.Input());
        var scan = Assert.Single(findings, f => f.Key == "findings.portScan");
        Assert.True(int.Parse(scan.Args["ports"]) >= 15);
        Assert.StartsWith(Server, scan.Args["to"]);
    }

    [Fact]
    public void Thresholds_change_what_is_reported()
    {
        var s = new Script();
        for (ushort i = 0; i < 6; i++) s.C((ushort)(40000 + i), (ushort)(2000 + i), 1000, 0, Syn, i * 100);
        Assert.DoesNotContain(SuspiciousTraffic.Analyze(s.Input()), f => f.Key == "findings.portScan");
        Assert.Contains(SuspiciousTraffic.Analyze(s.Input(), new SuspiciousThresholds(PortScanPorts: 5)), f => f.Key == "findings.portScan");
    }

    [Fact]
    public void Random_looking_and_long_dns_names_are_noticed_but_ordinary_ones_are_not()
    {
        var s = new Script();
        foreach (var (name, id) in new[] { ("www.example.com", 1), ("x7f3k9q2m8z1v4b6n0.example.net", 2), ("a" + new string('b', 60) + ".example.org", 3) })
            s.Send(Ethernet(0x0800, Ipv4(Client, "8.8.8.8", 17, Udp((ushort)(53000 + id), 53, ProtocolPayloads.DnsQuery((ushort)id, name)))), id);
        var findings = SuspiciousTraffic.Analyze(s.Input()).Where(f => f.Key.Contains("DnsName")).ToList();
        Assert.Equal(2, findings.Count);
        Assert.DoesNotContain(findings, f => f.Args["name"] == "www.example.com");
        Assert.True(SuspiciousTraffic.Entropy("x7f3k9q2m8z1v4b6n0") > SuspiciousTraffic.Entropy("internationalization"));
    }

    [Fact]
    public void Quality_needs_enough_data_and_penalises_retransmissions()
    {
        var calm = HttpVisit().Input();
        Assert.Null(QualityScore.Calculate(calm).Score);

        var s = new Script();
        s.Handshake(50001, 443, 0);
        uint seq = 1001;
        for (var i = 0; i < 60; i++)
        {
            s.C(50001, 443, seq, 5001, Psh | Ack, 30 + i * 10, new byte[100]);
            s.S(50001, 443, 5001, seq + 100, Ack, 40 + i * 10);
            seq += 100;
        }
        var good = QualityScore.Calculate(s.Input());
        Assert.True(good.Score >= 85, $"score {good.Score}");

        var bad = new Script();
        bad.Handshake(50001, 443, 0);
        seq = 1001;
        for (var i = 0; i < 60; i++)
        {
            bad.C(50001, 443, seq, 5001, Psh | Ack, 30 + i * 10, new byte[100]);
            bad.C(50001, 443, seq, 5001, Psh | Ack, 35 + i * 10, new byte[100]); // the same bytes again
            seq += 100;
        }
        var worse = QualityScore.Calculate(bad.Input());
        Assert.True(worse.Parts.Single(p => p.Id == "loss").PointsLost > 10);
    }

    [Fact]
    public void Expert_info_counts_problems_by_severity()
    {
        var s = new Script();
        s.Handshake(50001, 443, 0);
        s.C(50001, 443, 1001, 5001, Psh | Ack, 30, new byte[100]);
        s.C(50001, 443, 1001, 5001, Psh | Ack, 400, new byte[100]);
        s.C(50001, 443, 1101, 5001, Rst, 500);
        var report = ExpertInfo.Build(s.Input());
        Assert.Contains(report.Counts, c => c is { Severity: "warning", Key: "retransmission" });
        Assert.Contains(report.Counts, c => c is { Severity: "warning", Key: "reset" });
        Assert.Contains(report.Counts, c => c is { Severity: "chat", Key: "handshake" });
        Assert.All(ExpertInfo.Build(s.Input(), "warning").Items, i => Assert.Equal("warning", i.Severity));
        Assert.Equal("warning", report.Items[0].Severity);
    }

    [Fact]
    public void Follow_stream_orders_directions_and_skips_retransmitted_bytes()
    {
        var s = new Script();
        s.Handshake(50001, 80, 0);
        s.C(50001, 80, 1001, 5001, Psh | Ack, 30, Text("GET / HTTP/1.1\r\n\r\n"));
        s.C(50001, 80, 1001, 5001, Psh | Ack, 400, Text("GET / HTTP/1.1\r\n\r\n")); // retransmission
        s.S(50001, 80, 5001, 1019, Psh | Ack, 450, Text("HTTP/1.1 200 OK\r\n\r\nhi"));
        var input = s.Input();
        var key = input.Connections.Single().Key;
        var stream = FollowStream.Build(input, key)!;
        Assert.Equal(2, stream.Chunks.Count);
        Assert.True(stream.Chunks[0].FromClient);
        Assert.Equal("GET / HTTP/1.1\r\n\r\n", Encoding.ASCII.GetString(stream.Chunks[0].Data));
        Assert.StartsWith("HTTP/1.1 200", Encoding.ASCII.GetString(stream.Chunks[1].Data));
        Assert.Equal(1, stream.Retransmitted);
        Assert.Equal(18, stream.ClientBytes);
        Assert.Null(FollowStream.Build(input, "tcp:none"));
    }

    [Fact]
    public void Statistics_cover_hierarchy_lengths_endpoints_dns_and_http()
    {
        var input = HttpVisit().Input();
        var hierarchy = Statistics.ProtocolHierarchy(input);
        var eth = Assert.Single(hierarchy);
        Assert.Equal(input.Packets.Count, eth.Packets);
        Assert.Contains(eth.Children, c => c.Protocol.StartsWith("IPv4", StringComparison.OrdinalIgnoreCase) || c.Protocol.Contains("IP"));
        Assert.Equal(input.Packets.Count, Statistics.PacketLengths(input).Sum(b => b.Packets));
        Assert.Contains(Statistics.Endpoints(input), e => e.Address == Server && e.Country == "US");
        Assert.Equal(1, Statistics.Dns(input).Queries);
        var http = Statistics.Http(input);
        Assert.Equal(1, http.Requests);
        Assert.Contains(http.Methods, m => m.Name == "POST");
        Assert.Contains(http.StatusCodes, c => c.Name == "200");
        Assert.NotEmpty(Statistics.Conversations(input));
    }

    [Fact]
    public void Tracker_list_matches_subdomains_but_not_unrelated_names()
    {
        var list = TrackerList.Parse("""{ "domains": { "doubleclick.net": "advertising", "google-analytics.com": "analytics" } }""");
        Assert.Equal("advertising", list.Match("ad.g.doubleclick.net")?.Category);
        Assert.Equal("analytics", list.Match("GOOGLE-ANALYTICS.com.")?.Category);
        Assert.Null(list.Match("notdoubleclick.net"));
        Assert.Null(list.Match("net"));
        Assert.Equal(2, list.Count);
        Assert.Equal(0, TrackerList.Load("/no/such/folder").Count);
    }

    [Fact]
    public void Built_in_tracker_list_file_parses()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "trackers.json");
        var list = TrackerList.Parse(File.ReadAllText(path));
        Assert.True(list.Count > 50);
        Assert.NotNull(list.Match("www.googletagmanager.com"));
    }

    [Fact]
    public void Tracker_report_groups_hits_per_application()
    {
        var s = new Script();
        s.Handshake(50001, 443, 0);
        var list = TrackerList.Parse("""{ "domains": { "tracker.example": "advertising" } }""");
        var hits = TrackerReport.Analyze(s.Input(ip => "pixel.tracker.example"), list);
        var app = Assert.Single(hits);
        Assert.Equal(1, app.Trackers);
        Assert.Equal(1, app.Categories["advertising"]);
    }

    [Fact]
    public void Comparison_lists_added_removed_and_changed_entries()
    {
        var a = new CaptureSummary("A", 10, 100, 5, 1000, new Dictionary<string, long> { ["chrome"] = 800, ["old"] = 200 }, new Dictionary<string, long> { ["US"] = 1000 },
            new Dictionary<string, long>(), new Dictionary<string, long>(), 20, 0.1, 90);
        var b = a with { Label = "B", Apps = new Dictionary<string, long> { ["chrome"] = 500, ["new"] = 300 }, Countries = new Dictionary<string, long> { ["NL"] = 800 } };
        var result = CaptureComparison.Compare(a, b);
        Assert.Equal("changed", result.Apps.Single(r => r.Key == "chrome").Change);
        Assert.Equal("removed", result.Apps.Single(r => r.Key == "old").Change);
        Assert.Equal("added", result.Apps.Single(r => r.Key == "new").Change);
        Assert.Equal(-300, result.Apps.Single(r => r.Key == "chrome").Delta);
        Assert.Equal("added", result.Countries.Single(r => r.Key == "NL").Change);
        Assert.Equal("same", new CompareRow("x", 5, 5).Change);
    }

    [Fact]
    public void Summary_of_a_capture_holds_no_payload_and_matches_the_input()
    {
        var input = HttpVisit().Input();
        var summary = CaptureSummary.From(input, "visit");
        Assert.Equal(input.Packets.Count, summary.Packets);
        Assert.Equal("visit", summary.Label);
        Assert.Contains("example.com", summary.Domains.Keys);
        Assert.Contains("US", summary.Countries.Keys);
        Assert.DoesNotContain("abc", System.Text.Json.JsonSerializer.Serialize(summary));
    }
    [Fact]
    public void File_extractor_finds_a_chunked_gzip_download_and_names_it()
    {
        var s = new Script();
        s.Handshake(50001, 80, 0);
        var request = Text("GET /files/report.txt HTTP/1.1\r\nHost: files.example.test\r\n\r\n");
        s.C(50001, 80, 1001, 5001, Psh | Ack, 30, request);
        var plain = Encoding.ASCII.GetBytes("hello from the server, hello from the server");
        byte[] gz;
        using (var ms = new MemoryStream())
        {
            using (var g = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress, true)) g.Write(plain);
            gz = ms.ToArray();
        }
        var head = Text("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Encoding: gzip\r\nTransfer-Encoding: chunked\r\n\r\n");
        var chunked = head.Concat(Text(gz.Length.ToString("x") + "\r\n")).Concat(gz).Concat(Text("\r\n0\r\n\r\n")).ToArray();
        s.S(50001, 80, 5001, 1001 + (uint)request.Length, Psh | Ack, 60, chunked);

        var files = FileExtractor.Find(s.Input());
        var file = Assert.Single(files);
        Assert.Equal("report.txt", file.Name);
        Assert.Equal("text/plain", file.ContentType);
        Assert.Equal(plain.Length, file.Size);
        Assert.True(file.Complete);
        Assert.Equal("files.example.test", file.Host);
        Assert.Null(file.Data);

        var full = FileExtractor.Get(s.Input(), file.Connection, file.Index)!;
        Assert.Equal(plain, full.Data);
    }

    [Theory]
    [InlineData("../../Windows/system32/evil.dll", "evil.dll")]
    [InlineData("C:\\temp\\a.txt", "a.txt")]
    [InlineData("CON.txt", "fallback")]
    [InlineData("", "fallback")]
    [InlineData("a<b>.txt", "ab.txt")]
    public void File_names_are_made_safe(string input, string expected) =>
        Assert.Equal(expected, FileExtractor.SafeName(input, "fallback"));

    // ---------- TLS decryption with a key log ----------

    private static byte[] Hkdf13(byte[] secret, string label, int length)
    {
        var full = Encoding.ASCII.GetBytes("tls13 " + label);
        var info = new byte[] { (byte)(length >> 8), (byte)length, (byte)full.Length }.Concat(full).Concat(new byte[] { 0 }).ToArray();
        return System.Security.Cryptography.HKDF.Expand(System.Security.Cryptography.HashAlgorithmName.SHA256, secret, length, info);
    }

    private static byte[] Record(byte type, byte[] body) => new byte[] { type, 3, 3, (byte)(body.Length >> 8), (byte)body.Length }.Concat(body).ToArray();

    private static byte[] Hello(byte kind, byte[] random, int cipher)
    {
        // handshake type, 3-byte length, version, random, session id length 0 (+ cipher suite for ServerHello)
        var body = new List<byte> { 3, 3 };
        body.AddRange(random);
        body.Add(0);
        if (kind == 2) { body.Add((byte)(cipher >> 8)); body.Add((byte)cipher); body.Add(0); }
        else { body.AddRange([0, 2, 0x13, 0x01, 1, 0]); }
        var hs = new List<byte> { kind, 0, (byte)(body.Count >> 8), (byte)body.Count };
        hs.AddRange(body);
        return Record(22, hs.ToArray());
    }

    private static byte[] Seal13(byte[] secret, int seq, byte innerType, byte[] content)
    {
        var key = Hkdf13(secret, "key", 16);
        var nonce = Hkdf13(secret, "iv", 12);
        for (var i = 0; i < 8; i++) nonce[11 - i] ^= (byte)((ulong)seq >> (8 * i));
        var plain = content.Concat(new[] { innerType }).ToArray();
        var length = plain.Length + 16;
        var header = new byte[] { 23, 3, 3, (byte)(length >> 8), (byte)length };
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var g = new System.Security.Cryptography.AesGcm(key, 16);
        g.Encrypt(nonce, plain, cipher, tag, header);
        return header.Concat(cipher).Concat(tag).ToArray();
    }

    [Fact]
    public void Tls13_application_data_is_decrypted_with_the_key_log()
    {
        var clientRandom = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var serverRandom = Enumerable.Range(100, 32).Select(i => (byte)i).ToArray();
        var clientSecret = Enumerable.Range(0, 32).Select(i => (byte)(i * 3)).ToArray();
        var serverSecret = Enumerable.Range(0, 32).Select(i => (byte)(i * 5 + 1)).ToArray();

        var s = new Script();
        s.Handshake(50002, 443, 0);
        var ch = Hello(1, clientRandom, 0);
        s.C(50002, 443, 1001, 5001, Psh | Ack, 30, ch);
        var sh = Hello(2, serverRandom, 0x1301);
        // A handshake-keyed record the decryptor must skip without losing count.
        var skipped = Seal13(Enumerable.Repeat((byte)9, 32).ToArray(), 0, 22, Text("handshake stuff"));
        var request = Text("GET /secret.txt HTTP/1.1\r\nHost: tls.example.test\r\n\r\n");
        var response = Text("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 11\r\n\r\nsecret body");
        var serverBytes = sh.Concat(skipped).Concat(Seal13(serverSecret, 0, 23, response)).ToArray();
        var requestRecord = Seal13(clientSecret, 0, 23, request);
        s.S(50002, 443, 5001, 1001 + (uint)ch.Length, Psh | Ack, 60, serverBytes);
        s.C(50002, 443, 1001 + (uint)ch.Length, 5001 + (uint)serverBytes.Length, Psh | Ack, 90, requestRecord);

        var keys = new TlsKeyLog();
        var cr = Convert.ToHexString(clientRandom).ToLowerInvariant();
        keys.Add($"# comment\nCLIENT_TRAFFIC_SECRET_0 {cr} {Convert.ToHexString(clientSecret).ToLowerInvariant()}\nSERVER_TRAFFIC_SECRET_0 {cr} {Convert.ToHexString(serverSecret).ToLowerInvariant()}\nnonsense line\n");
        Assert.Equal(2, keys.Count);

        var input = s.Input();
        var key = input.Connections.Single().Key;
        var plain = TlsDecryptor.Decrypt(input, key, keys)!;
        Assert.Contains(plain.Chunks, c => c.FromClient && Encoding.ASCII.GetString(c.Data).StartsWith("GET /secret.txt"));
        Assert.Contains(plain.Chunks, c => !c.FromClient && Encoding.ASCII.GetString(c.Data).EndsWith("secret body"));

        // The same capture without the secrets stays unreadable.
        Assert.Null(TlsDecryptor.Decrypt(input, key, new TlsKeyLog()));

        // HTTP files inside TLS are found too.
        var file = Assert.Single(FileExtractor.Find(input, keys: keys));
        Assert.Equal("secret.txt", file.Name);
        Assert.Equal(11, file.Size);
    }

    [Fact]
    public void Key_log_ignores_bad_lines()
    {
        var keys = new TlsKeyLog();
        keys.Add("CLIENT_RANDOM zz 00\nCLIENT_RANDOM " + new string('a', 64) + " " + new string('b', 10) + "\n");
        Assert.Equal(0, keys.Count);
    }

    private static byte[] Prf12(byte[] secret, string label, byte[] seed, int length)
    {
        var ls = Encoding.ASCII.GetBytes(label).Concat(seed).ToArray();
        var output = new List<byte>();
        var a = ls;
        while (output.Count < length)
        {
            a = System.Security.Cryptography.HMACSHA256.HashData(secret, a);
            output.AddRange(System.Security.Cryptography.HMACSHA256.HashData(secret, a.Concat(ls).ToArray()));
        }
        return output.Take(length).ToArray();
    }

    [Fact]
    public void Tls12_gcm_application_data_is_decrypted_with_client_random_secrets()
    {
        var clientRandom = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var serverRandom = Enumerable.Range(50, 32).Select(i => (byte)i).ToArray();
        var master = Enumerable.Range(0, 48).Select(i => (byte)(i * 7)).ToArray();
        var block = Prf12(master, "key expansion", serverRandom.Concat(clientRandom).ToArray(), 40);
        byte[] clientKey = block[..16], serverKey = block[16..32], clientIv = block[32..36], serverIv = block[36..40];

        byte[] Seal(byte[] key, byte[] iv, ulong seq, byte type, byte[] plain)
        {
            var explicitNonce = BitConverter.GetBytes(seq).Reverse().ToArray();
            var aad = explicitNonce.Concat(new byte[] { type, 3, 3, (byte)(plain.Length >> 8), (byte)plain.Length }).ToArray();
            var cipher = new byte[plain.Length];
            var tag = new byte[16];
            using var g = new System.Security.Cryptography.AesGcm(key, 16);
            g.Encrypt(iv.Concat(explicitNonce).ToArray(), plain, cipher, tag, aad);
            return Record(type, explicitNonce.Concat(cipher).Concat(tag).ToArray());
        }

        var s = new Script();
        s.Handshake(50003, 443, 0);
        var ch = Hello(1, clientRandom, 0);
        s.C(50003, 443, 1001, 5001, Psh | Ack, 30, ch);
        var sh = Hello(2, serverRandom, 0xC02F);
        var ccs = new byte[] { 20, 3, 3, 0, 1, 1 };
        var serverBytes = sh.Concat(ccs).Concat(Seal(serverKey, serverIv, 0, 22, Text("finished-data!!!"))).Concat(Seal(serverKey, serverIv, 1, 23, Text("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nhi"))).ToArray();
        s.S(50003, 443, 5001, 1001 + (uint)ch.Length, Psh | Ack, 60, serverBytes);
        var clientBytes = ccs.Concat(Seal(clientKey, clientIv, 0, 22, Text("finished-data!!!"))).Concat(Seal(clientKey, clientIv, 1, 23, Text("GET /x HTTP/1.1\r\nHost: a\r\n\r\n"))).ToArray();
        s.C(50003, 443, 1001 + (uint)ch.Length, 5001 + (uint)serverBytes.Length, Psh | Ack, 90, clientBytes);

        var keys = new TlsKeyLog();
        keys.Add($"CLIENT_RANDOM {Convert.ToHexString(clientRandom).ToLowerInvariant()} {Convert.ToHexString(master).ToLowerInvariant()}");
        var input = s.Input();
        var plain = TlsDecryptor.Decrypt(input, input.Connections.Single().Key, keys)!;
        Assert.Contains(plain.Chunks, c => c.FromClient && Encoding.ASCII.GetString(c.Data).StartsWith("GET /x"));
        Assert.Contains(plain.Chunks, c => !c.FromClient && Encoding.ASCII.GetString(c.Data).EndsWith("hi"));
    }

    [Fact]
    public void Rtp_stream_reports_codec_loss_jitter_and_exports_wav()
    {
        var s = new Script();
        for (var n = 0; n < 12; n++)
        {
            if (n == 5) continue; // one packet lost
            var rtp = new byte[12 + 160];
            rtp[0] = 0x80; rtp[1] = 0; // version 2, PCMU
            rtp[2] = (byte)(n >> 8); rtp[3] = (byte)n;
            var ts = (uint)(n * 160);
            rtp[4] = (byte)(ts >> 24); rtp[5] = (byte)(ts >> 16); rtp[6] = (byte)(ts >> 8); rtp[7] = (byte)ts;
            rtp[8] = 0xAB; rtp[11] = 0x01;
            for (var k = 12; k < rtp.Length; k++) rtp[k] = 0xFF; // PCMU silence
            s.Send(Ipv4Udp(Client, Server, 16384, 20000, rtp), n * 20.0);
        }
        // DNS must not be mistaken for RTP.
        s.Send(Ipv4Udp(Client, "8.8.8.8", 53000, 53, ProtocolPayloads.DnsQuery(1, "a.example")), 300);

        var input = s.Input();
        var stream = Assert.Single(RtpAnalysis.Streams(input));
        Assert.Equal("G.711 PCMU", stream.Codec);
        Assert.Equal(11, stream.Packets);
        Assert.Equal(1, stream.Lost);
        Assert.InRange(stream.LostPercent, 8, 9.5);
        Assert.True(stream.CanExportAudio);

        var wav = RtpAnalysis.ToWav(input, stream.Id)!;
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(44 + 11 * 160 * 2, wav.Length);
        Assert.Equal(0, BitConverter.ToInt16(wav, 44)); // PCMU 0xFF is silence
    }

}

public class InsightsScanTests
{
    [Fact]
    public void Scan_targets_are_not_listed_as_sites_plaintext_or_unusual_ports()
    {
        var pipeline = new DissectionPipeline(BuiltInDissectors.Create());
        var engine = new NetEventEngine(Guid.NewGuid());
        var events = new List<NetEvent>();
        var packets = new List<PacketInfo>();
        for (ushort i = 0; i < 25; i++)
        {
            var p = pipeline.Decode(RawAt(Ipv4Tcp("203.0.113.9", "192.168.1.20", 40000, (ushort)(20 + i), 7000, 0, Syn), i * 50), i + 1);
            packets.Add(p);
            events.AddRange(engine.Process(p));
        }
        var input = new AnalysisInput { Connections = engine.Connections, Events = events, Packets = packets };
        Assert.Empty(Waterfall.Sites(input));
        Assert.Empty(PlaintextWarnings.Analyze(input));
        Assert.DoesNotContain(SuspiciousTraffic.Analyze(input), f => f.Key == "findings.unusualPort");
        Assert.Contains(SuspiciousTraffic.Analyze(input, new SuspiciousThresholds(FailedConnections: 5)), f => f.Key == "findings.failedToHost" || f.Key == "findings.failedConnections");
    }

}
