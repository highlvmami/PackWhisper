using System.Text;
using PackWhisper.Insights.Analysis;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;
using Script = PackWhisper.Insights.Tests.InsightsTests.Script;

namespace PackWhisper.Insights.Tests;

public class Stage16InsightsTests
{
    private const string Client = "192.168.1.20", Server = "93.184.216.34";

    private static byte[] Text(string s) => Encoding.ASCII.GetBytes(s);

    private static Script LossyDownload()
    {
        var s = new Script();
        s.Handshake(50000, 80, 0);
        s.C(50000, 80, 1001, 5001, Psh | Ack, 30, Text("GET /big HTTP/1.1\r\nHost: files.example.test\r\n\r\n"));
        uint seq = 5001;
        for (var i = 0; i < 6; i++)
        {
            s.S(50000, 80, seq, 1050, Psh | Ack, 60 + i * 10, new byte[1000]);
            seq += 1000;
        }

        // The same segments again: retransmissions.
        for (var i = 0; i < 4; i++) s.S(50000, 80, 5001 + (uint)i * 1000, 1050, Psh | Ack, 300 + i * 5, new byte[1000]);
        return s;
    }

    [Fact]
    public void Tcp_diagnosis_reports_loss_with_evidence_packets()
    {
        var rows = TcpDiagnosis.Build(LossyDownload().Input());
        var row = Assert.Single(rows);
        var loss = Assert.Single(row.Findings, f => f.Key == "loss");
        Assert.NotEmpty(loss.Packets);
        Assert.Equal("files.example.test", row.Host);
    }

    [Fact]
    public void Tcp_diagnosis_finds_unanswered_connection_attempts_and_resets()
    {
        var s = new Script();
        s.C(51000, 8080, 1000, 0, Syn, 0);
        s.C(51000, 8080, 1000, 0, Syn, 1000);
        s.C(51000, 8080, 1000, 0, Syn, 3000);
        s.Handshake(52000, 80, 4000);
        s.S(52000, 80, 5001, 1001, Rst, 4100);
        var rows = TcpDiagnosis.Build(s.Input());
        Assert.Contains(rows, r => r.Findings.Any(f => f.Key == "noAnswer" && f.Severity == "error"));
        Assert.Contains(rows, r => r.Findings.Any(f => f.Key == "resetByServer"));
    }

    [Fact]
    public void Story_names_the_problems_and_the_verdict()
    {
        var story = Story.Build(LossyDownload().Input());
        Assert.Equal("overview", story.Items[0].Key);
        Assert.Contains(story.Items, i => i.Key == "retransmissions" && i.Severity != "ok");
        Assert.Contains(story.Items, i => i.Key == "topTalker");
        Assert.NotEqual("healthy", story.Verdict);
        Assert.Equal("empty", Story.Build(new AnalysisInput { Connections = [], Events = [] }).Verdict);
    }

    [Fact]
    public void Timeline_counts_every_packet_once_and_marks_problems()
    {
        var s = LossyDownload();
        var t = Timeline.Build(s.Input(), 20);
        Assert.Equal(s.Packets.Count, t.Buckets.Sum(b => b.Packets));
        Assert.Equal(20, t.Buckets.Count);
        Assert.Contains(t.Marks, m => m.Problem);
        Assert.True(t.Buckets.Sum(b => b.Problems) > 0);
        Assert.Empty(Timeline.Build(new AnalysisInput { Connections = [], Events = [] }).Buckets);
    }

    [Fact]
    public void Latency_has_percentiles_and_a_histogram_per_group()
    {
        var result = AppLatency.Build(LossyDownload().Input());
        Assert.Equal("site", result.GroupedBy);
        var handshake = Assert.Single(result.Rows, r => r.Metric == "handshake");
        Assert.InRange(handshake.P50Ms, 19, 22);
        Assert.Equal(handshake.Count, handshake.Histogram.Sum());
    }

    [Fact]
    public void Dns_report_counts_failures_and_unanswered_queries()
    {
        var s = new Script();
        s.Send(Ethernet(0x0800, Ipv4(Client, "8.8.8.8", 17, Udp(53000, 53, ProtocolPayloads.DnsQuery(1, "missing.example.test")))), 0);
        s.Send(Ethernet(0x0800, Ipv4("8.8.8.8", Client, 17, Udp(53, 53000, ProtocolPayloads.DnsResponse(1, "missing.example.test", rcode: 3)))), 20);
        s.Send(Ethernet(0x0800, Ipv4(Client, "8.8.8.8", 17, Udp(53001, 53, ProtocolPayloads.DnsQuery(2, "silent.example.test")))), 50);
        var report = DnsReport.Build(s.Input());
        Assert.Equal(2, report.Queries);
        Assert.Equal(1, report.Failures);
        Assert.Equal(1, report.Unanswered);
        Assert.Contains(report.Problems, p => p.Name == "missing.example.test" && p.Failures == 1);
        Assert.Contains(report.Problems, p => p.Name == "silent.example.test" && p.Unanswered == 1);
    }

    [Theory]
    [InlineData("TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256", false)]
    [InlineData("TLS_RSA_WITH_RC4_128_SHA", true)]
    [InlineData("TLS_RSA_WITH_3DES_EDE_CBC_SHA", true)]
    [InlineData("TLS_AES_256_GCM_SHA384", false)]
    public void Weak_ciphers_are_recognised(string name, bool weak) => Assert.Equal(weak, TlsReport.WeakCipher(name));

    [Fact]
    public void Certificate_names_match_exact_and_wildcard()
    {
        var cert = new TlsCertificateInfo("CN=example.test", "CN=Issuer", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30), "RSA", 2048, "sha256RSA", false, ["example.test", "*.cdn.example.test"], 1);
        Assert.True(TlsReport.NameMatches("example.test", cert));
        Assert.True(TlsReport.NameMatches("img.cdn.example.test", cert));
        Assert.False(TlsReport.NameMatches("a.b.cdn.example.test", cert));
        Assert.False(TlsReport.NameMatches("other.test", cert));
    }
}
