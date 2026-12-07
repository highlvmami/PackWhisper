using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Dissectors.Tests;

public class ApplicationDissectorTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    private static PacketInfo Decode(byte[] frame) => Pipeline.Decode(Raw(frame), 1);

    [Fact]
    public void Dns_query_is_decoded()
    {
        var p = Decode(Ipv4Udp("192.168.1.20", "192.168.1.1", 53000, 53, ProtocolPayloads.DnsQuery(0x1a2b, "www.example.com")));
        Assert.Equal("DNS", p.Protocol);
        var dns = Assert.IsType<DnsMessage>(Assert.Single(p.Facts.Messages));
        Assert.False(dns.IsResponse);
        Assert.Equal("www.example.com", dns.QueryName);
        Assert.Equal("Standard query 0x1a2b A www.example.com", p.Info);
    }

    [Fact]
    public void Dns_response_follows_compression_pointers_and_cname()
    {
        var payload = ProtocolPayloads.DnsResponse(7, "www.example.com", cname: "edge.cdn.example.net", addresses: ["93.184.216.34", "2001:db8::1"]);
        var p = Decode(Ipv4Udp("192.168.1.1", "192.168.1.20", 53, 53000, payload));
        var dns = Assert.IsType<DnsMessage>(Assert.Single(p.Facts.Messages));
        Assert.True(dns.IsResponse);
        Assert.Equal(3, dns.Answers.Count);
        Assert.Equal("CNAME", dns.Answers[0].TypeName);
        Assert.Equal("edge.cdn.example.net", dns.Answers[0].Data);
        Assert.Equal("edge.cdn.example.net", dns.Answers[1].Name);
        Assert.Equal("93.184.216.34", dns.Answers[1].Data);
        Assert.Equal("AAAA", dns.Answers[2].TypeName);
        Assert.Equal(60u, dns.Answers[2].Ttl);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "dns.answer");
    }

    [Fact]
    public void Dns_nxdomain_is_named()
    {
        var p = Decode(Ipv4Udp("192.168.1.1", "192.168.1.20", 53, 53000, ProtocolPayloads.DnsResponse(9, "nope.example", rcode: 3)));
        var dns = Assert.IsType<DnsMessage>(Assert.Single(p.Facts.Messages));
        Assert.Equal("NXDOMAIN", dns.ResponseCodeName);
        Assert.Contains("NXDOMAIN", p.Info);
    }

    [Fact]
    public void Dns_pointer_loop_is_reported_as_malformed_not_crash()
    {
        byte[] loop = [0, 1, 0x01, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0xC0, 12, 0, 1, 0, 1];
        var p = Decode(Ipv4Udp("192.168.1.20", "192.168.1.1", 53000, 53, loop));
        Assert.StartsWith("Malformed DNS", p.Info);
    }

    [Fact]
    public void Dhcp_ack_carries_lease_router_and_dns()
    {
        var payload = ProtocolPayloads.Dhcp(2, 5, 0xdeadbeef, "192.168.1.20",
        [
            (1, [255, 255, 255, 0]), (3, [192, 168, 1, 1]), (6, [192, 168, 1, 1, 9, 9, 9, 9]), (51, [0, 0, 0x0e, 0x10]), (54, [192, 168, 1, 1]),
        ]);
        var p = Decode(Ipv4Udp("192.168.1.1", "255.255.255.255", 67, 68, payload));
        var dhcp = Assert.IsType<DhcpMessage>(Assert.Single(p.Facts.Messages));
        Assert.Equal(NetEventKind.DhcpAck, dhcp.Kind);
        Assert.Equal("192.168.1.20", dhcp.YourAddress!.ToString());
        Assert.Equal("192.168.1.1", Assert.Single(dhcp.Routers).ToString());
        Assert.Equal(2, dhcp.DnsServers.Count);
        Assert.Equal(TimeSpan.FromHours(1), dhcp.LeaseTime);
        Assert.Equal("DHCP ACK - Transaction ID 0xdeadbeef - 192.168.1.20", p.Info);
    }

    [Fact]
    public void Arp_request_and_reply_read_like_the_textbook()
    {
        var request = Decode(Ethernet(0x0806, ProtocolPayloads.Arp(1, "192.168.1.20", MacA, "192.168.1.1", new byte[6])));
        Assert.Equal("Who has 192.168.1.1? Tell 192.168.1.20", request.Info);
        var reply = Decode(Ethernet(0x0806, ProtocolPayloads.Arp(2, "192.168.1.1", MacB, "192.168.1.20", MacA)));
        Assert.Equal("192.168.1.1 is at 02:00:00:00:00:0b", reply.Info);
        Assert.Equal(NetEventKind.ArpReply, Assert.Single(reply.Facts.Messages).Kind);
    }

    [Fact]
    public void Icmp_echo_and_time_exceeded()
    {
        var echo = Decode(Ethernet(0x0800, Ipv4("192.168.1.20", "9.9.9.9", 1, ProtocolPayloads.IcmpEcho(8, 0x42, 1))));
        var msg = Assert.IsType<IcmpMessage>(Assert.Single(echo.Facts.Messages));
        Assert.Equal(NetEventKind.IcmpEchoRequest, msg.Kind);
        Assert.Equal(0x42, msg.Identifier);

        var exceeded = Decode(Ethernet(0x0800, Ipv4("10.0.0.1", "192.168.1.20", 1, ProtocolPayloads.IcmpError(11, 0, "192.168.1.20", "9.9.9.9"))));
        var err = Assert.IsType<IcmpMessage>(Assert.Single(exceeded.Facts.Messages));
        Assert.Equal(NetEventKind.IcmpTimeExceeded, err.Kind);
        Assert.Equal("9.9.9.9", err.OriginalDestination!.ToString());

        var unreachable = Decode(Ethernet(0x0800, Ipv4("9.9.9.9", "192.168.1.20", 1, ProtocolPayloads.IcmpError(3, 3, "192.168.1.20", "9.9.9.9"))));
        Assert.Equal("Destination unreachable (Port unreachable) for 9.9.9.9", unreachable.Info);
    }

    [Fact]
    public void Icmpv6_echo_is_decoded()
    {
        var p = Decode(Ethernet(0x86DD, Ipv6("2001:db8::20", "2001:db8::1", 58, ProtocolPayloads.IcmpEcho(128, 7, 3))));
        Assert.Equal("ICMPv6", p.Protocol);
        Assert.Equal(NetEventKind.IcmpEchoRequest, Assert.Single(p.Facts.Messages).Kind);
    }

    [Fact]
    public void Quic_initial_shows_version()
    {
        var p = Decode(Ipv4Udp("192.168.1.20", "142.250.1.1", 50000, 443, ProtocolPayloads.QuicInitial()));
        Assert.Equal("QUIC", p.Protocol);
        Assert.Equal("Initial, QUIC v1", p.Info);
        Assert.Equal("QUIC v1", Assert.IsType<QuicPacketInfo>(Assert.Single(p.Facts.Messages)).Version);
    }

    [Fact]
    public void Udp_443_without_quic_bits_stays_data()
    {
        var p = Decode(Ipv4Udp("192.168.1.20", "142.250.1.1", 50000, 443, [0x00, 1, 2, 3, 4, 5]));
        Assert.Equal("UDP", p.Protocol);
    }

    [Fact]
    public void Tls_client_hello_record_is_named()
    {
        var p = Decode(Ipv4Tcp("192.168.1.20", "93.184.216.34", 50000, 443, 1, 1, Ack | Psh, ProtocolPayloads.TlsClientHello("example.com")));
        Assert.Equal("TLS", p.Protocol);
        Assert.Equal("Client Hello", p.Info);
    }

    [Fact]
    public void Tls_parser_reads_sni_alpn_and_version()
    {
        var record = ProtocolPayloads.TlsClientHello("example.com");
        var hello = TlsParser.ParseHello(1, record.AsSpan(9));
        Assert.Equal("example.com", hello.ServerName);
        Assert.Equal(["h2", "http/1.1"], hello.Alpn);
        Assert.Equal("TLS 1.3", hello.Version);
        Assert.Contains("TLS_AES_128_GCM_SHA256", hello.CipherSuites);
        Assert.DoesNotContain(hello.CipherSuites, s => s.StartsWith("0x0a0a"));
    }

    [Fact]
    public void Http_request_line_is_the_summary()
    {
        var p = Decode(Ipv4Tcp("192.168.1.20", "203.0.113.5", 50000, 80, 1, 1, Ack | Psh,
            ProtocolPayloads.Http("GET /index.html HTTP/1.1\nHost: example.org\n\n")));
        Assert.Equal("HTTP", p.Protocol);
        Assert.Equal("GET /index.html HTTP/1.1", p.Info);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "http.header" && f.Value == "Host: example.org");
    }

    [Fact]
    public void Http_parser_handles_content_length_and_chunked_bodies()
    {
        var parser = new HttpParser.DirectionParser(requests: false);
        parser.ExpectResponseTo("GET");
        parser.ExpectResponseTo("GET");
        var first = parser.Feed(ProtocolPayloads.Http("HTTP/1.1 200 OK\nContent-Length: 5\n\nhel"));
        Assert.Empty(first);
        var done = parser.Feed("lo"u8);
        var ok = Assert.Single(done);
        Assert.Equal(200, ok.StatusCode);
        Assert.Equal("hello", ok.BodyPreview);

        var chunked = parser.Feed(ProtocolPayloads.Http("HTTP/1.1 404 Not Found\nTransfer-Encoding: chunked\n\n4\nWiki\n5\npedia\n0\n\n"));
        var notFound = Assert.Single(chunked);
        Assert.Equal(404, notFound.StatusCode);
        Assert.Equal("Not Found", notFound.Reason);
        Assert.Equal(9, notFound.BodyLength);
        Assert.Equal("Wikipedia", notFound.BodyPreview);
    }

    [Fact]
    public void Http_response_to_head_has_no_body()
    {
        var parser = new HttpParser.DirectionParser(requests: false);
        parser.ExpectResponseTo("HEAD");
        var messages = parser.Feed(ProtocolPayloads.Http("HTTP/1.1 200 OK\nContent-Length: 1000\n\n"));
        Assert.Equal(0, Assert.Single(messages).BodyLength);
    }

    [Fact]
    public void Http_body_preview_is_capped()
    {
        var parser = new HttpParser.DirectionParser(requests: true);
        var body = new string('x', 10_000);
        var messages = parser.Feed(ProtocolPayloads.Http($"POST /form HTTP/1.1\nContent-Length: {body.Length}\n\n{body}"));
        var post = Assert.Single(messages);
        Assert.Equal(10_000, post.BodyLength);
        Assert.Equal(HttpParser.PreviewLimit, post.BodyPreview!.Length);
    }
}
