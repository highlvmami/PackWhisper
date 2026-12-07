using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Tracking;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Core.Tests;

/// <summary>Feeds hand-built conversations through dissectors + tracking and checks the events (B1, B9, B10).</summary>
public class ConnectionTrackingTests
{
    private const string Client = "192.168.1.20", Server = "93.184.216.34";
    private const ushort CPort = 50000, SPort = 443;

    private sealed class Script
    {
        private readonly DissectionPipeline _pipeline = new(BuiltInDissectors.Create());
        private long _number;
        public NetEventEngine Engine { get; } = new(Guid.NewGuid(), streamAnalyzers: BuiltInDissectors.CreateStreamAnalyzers());
        public List<NetEvent> Events { get; } = new();
        public List<PacketInfo> Packets { get; } = new();

        public IReadOnlyList<NetEvent> Send(byte[] frame, double ms)
        {
            var packet = _pipeline.Decode(RawAt(frame, ms), ++_number);
            Packets.Add(packet);
            var events = Engine.Process(packet);
            Events.AddRange(events);
            return events;
        }

        public IReadOnlyList<NetEvent> C(uint seq, uint ack, byte flags, double ms, byte[]? data = null, ushort win = 64240, byte[]? options = null) =>
            Send(Ipv4Tcp(Client, Server, CPort, SPort, seq, ack, flags, data, win, options), ms);

        public IReadOnlyList<NetEvent> S(uint seq, uint ack, byte flags, double ms, byte[]? data = null, ushort win = 65535, byte[]? options = null) =>
            Send(Ipv4Tcp(Server, Client, SPort, CPort, seq, ack, flags, data, win, options), ms);

        public TcpConnection Connection => Assert.IsType<TcpConnection>(Assert.Single(Engine.Connections));

        public IEnumerable<NetEventKind> Kinds => Events.Select(e => e.Kind);

        /// <summary>Client ISN 1000, server ISN 5000; handshake at 0 / 20 / 21 ms.</summary>
        public void Handshake()
        {
            C(1000, 0, Syn, 0);
            S(5000, 1001, Syn | Ack, 20);
            C(1001, 5001, Ack, 21);
        }
    }

    private static byte[] Bytes(int n, byte fill = (byte)'x') => Enumerable.Repeat(fill, n).ToArray();

    [Fact]
    public void Handshake_drives_both_state_machines_and_uses_relative_numbers()
    {
        var s = new Script();
        s.C(1000, 0, Syn, 0);
        Assert.Equal(TcpState.SynSent, s.Connection.ClientState);
        Assert.Equal(TcpState.Listen, s.Connection.ServerState);
        s.S(5000, 1001, Syn | Ack, 20);
        Assert.Equal(TcpState.SynReceived, s.Connection.ServerState);
        var last = s.C(1001, 5001, Ack, 21);

        Assert.Contains(last, e => e.Kind == NetEventKind.TcpHandshakeComplete);
        Assert.Equal(TcpState.Established, s.Connection.ClientState);
        Assert.Equal(TcpState.Established, s.Connection.ServerState);
        Assert.Equal([NetEventKind.TcpSyn, NetEventKind.TcpSynAck, NetEventKind.RttSample, NetEventKind.TcpAck, NetEventKind.TcpHandshakeComplete], s.Kinds);
        var ack = s.Events.OfType<TcpEvent>().Last(e => e.Kind == NetEventKind.TcpAck);
        Assert.Equal(1, ack.RelativeSeq);
        Assert.Equal(1, ack.RelativeAck);
        Assert.Equal(1001u, ack.RawSeq);
        Assert.Equal("50000 → 443 [ACK] Seq=1 Ack=1 Win=64240 Len=0", s.Packets[^1].Info);
        Assert.Equal(TimeSpan.FromMilliseconds(20), s.Connection.HandshakeRtt);
        Assert.Equal(TrafficDirection.Outbound, ack.Direction);
    }

    [Fact]
    public void Four_way_close_reaches_time_wait_and_closed()
    {
        var s = new Script();
        s.Handshake();
        s.C(1001, 5001, Fin | Ack, 30);
        Assert.Equal(TcpState.FinWait1, s.Connection.ClientState);
        Assert.Equal(TcpState.CloseWait, s.Connection.ServerState);
        s.S(5001, 1002, Ack, 40);
        Assert.Equal(TcpState.FinWait2, s.Connection.ClientState);
        s.S(5001, 1002, Fin | Ack, 41);
        Assert.Equal(TcpState.TimeWait, s.Connection.ClientState);
        Assert.Equal(TcpState.LastAck, s.Connection.ServerState);
        var final = s.C(1002, 5002, Ack, 42);
        Assert.Equal(TcpState.Closed, s.Connection.ServerState);
        Assert.True(s.Connection.Closed);
        Assert.Contains(final, e => e.Kind == NetEventKind.TcpConnectionClosed);
        Assert.Equal(2, s.Kinds.Count(k => k == NetEventKind.TcpFin));
    }

    [Fact]
    public void Simultaneous_close_goes_through_closing()
    {
        var s = new Script();
        s.Handshake();
        s.C(1001, 5001, Fin | Ack, 30);
        s.S(5001, 1001, Fin | Ack, 30.5); // server sends its FIN before seeing the client's
        Assert.Equal(TcpState.Closing, s.Connection.ClientState);
        Assert.Equal(TcpState.Closing, s.Connection.ServerState);
        s.S(5002, 1002, Ack, 31);
        s.C(1002, 5002, Ack, 31.5);
        Assert.Equal(TcpState.TimeWait, s.Connection.ClientState);
        Assert.Equal(TcpState.TimeWait, s.Connection.ServerState);
        Assert.True(s.Connection.Closed);
    }

    [Fact]
    public void Reset_closes_immediately()
    {
        var s = new Script();
        s.C(1000, 0, Syn, 0);
        var events = s.S(0, 1001, Rst | Ack, 5);
        Assert.Contains(events, e => e.Kind == NetEventKind.TcpReset);
        Assert.Contains(events, e => e.Kind == NetEventKind.TcpConnectionClosed);
        Assert.True(s.Connection.WasReset);
        Assert.Equal(TcpState.Closed, s.Connection.ClientState);
    }

    [Fact]
    public void Retransmission_is_detected_and_excluded_from_rtt()
    {
        var s = new Script();
        s.Handshake();
        s.C(1001, 5001, Ack | Psh, 30, Bytes(100));
        var again = s.C(1001, 5001, Ack | Psh, 330, Bytes(100)); // RTO fired, same bytes again
        Assert.Contains(again, e => e.Kind == NetEventKind.TcpRetransmission);
        Assert.StartsWith("[TCP Retransmission]", s.Packets[^1].Info);
        var ackEvents = s.S(5001, 1101, Ack, 350);
        Assert.DoesNotContain(ackEvents, e => e.Kind == NetEventKind.RttSample); // Karn's algorithm
        Assert.Equal(1, s.Connection.Retransmissions);
    }

    [Fact]
    public void Three_duplicate_acks_then_fast_retransmission()
    {
        var s = new Script();
        s.Handshake();
        // Client sends four segments; the first is lost, the server acks 1 three more times.
        s.C(1001, 5001, Ack, 30, Bytes(100));
        s.C(1101, 5001, Ack, 31, Bytes(100));
        s.C(1201, 5001, Ack, 32, Bytes(100));
        s.C(1301, 5001, Ack, 33, Bytes(100));
        // The server already acknowledged 1001 in its SYN-ACK, so each of these is a duplicate ACK.
        var dup1 = s.S(5001, 1001, Ack, 50);
        s.S(5001, 1001, Ack, 51);
        var dup3 = s.S(5001, 1001, Ack, 52);
        Assert.Equal(1, dup1.OfType<TcpEvent>().Single().DuplicateAckCount);
        Assert.Equal(NetEventKind.TcpDuplicateAck, dup3.OfType<TcpEvent>().Single().Kind);
        Assert.Equal(3, dup3.OfType<TcpEvent>().Single().DuplicateAckCount);
        Assert.StartsWith("[TCP Dup ACK #2]", s.Packets[^2].Info);

        var fast = s.C(1001, 5001, Ack, 54, Bytes(100));
        Assert.Equal(NetEventKind.TcpFastRetransmission, fast.OfType<TcpEvent>().Single().Kind);
        Assert.Equal(1, s.Connection.FastRetransmissions);
    }

    [Fact]
    public void Out_of_order_segment_fills_a_gap()
    {
        var s = new Script();
        s.Handshake();
        s.C(1101, 5001, Ack, 30, Bytes(100)); // second segment arrives first (first one delayed)
        Assert.StartsWith("[TCP Previous segment not captured]", s.Packets[^1].Info);
        var late = s.C(1001, 5001, Ack, 31, Bytes(100));
        Assert.Equal(NetEventKind.TcpOutOfOrder, late.OfType<TcpEvent>().Single().Kind);
    }

    [Fact]
    public void Zero_window_and_window_update()
    {
        var s = new Script();
        s.Handshake();
        s.C(1001, 5001, Ack, 30, Bytes(100));
        var zero = s.S(5001, 1101, Ack, 40, win: 0);
        Assert.Contains(zero, e => e.Kind == NetEventKind.TcpZeroWindow);
        var update = s.S(5001, 1101, Ack, 90, win: 8192);
        Assert.Equal(NetEventKind.TcpWindowUpdate, update.OfType<TcpEvent>().Single().Kind);
        Assert.Equal(1, s.Connection.ZeroWindows);
    }

    [Fact]
    public void Rtt_samples_and_statistics()
    {
        var s = new Script();
        s.Handshake();
        s.C(1001, 5001, Ack | Psh, 100, Bytes(10));
        var first = s.S(5001, 1011, Ack, 130);
        var sample = Assert.IsType<RttSampleEvent>(Assert.Single(first, e => e.Kind == NetEventKind.RttSample));
        Assert.Equal(TimeSpan.FromMilliseconds(30), sample.Rtt);
        s.C(1011, 5001, Ack | Psh, 200, Bytes(10));
        s.S(5001, 1021, Ack, 250);
        var stats = s.Connection.Rtt;
        Assert.Equal(3, stats.Count); // handshake + 2 data samples
        Assert.Equal(TimeSpan.FromMilliseconds(20), stats.Min);
        Assert.Equal(TimeSpan.FromMilliseconds(50), stats.Max);
        Assert.Equal(100.0 / 3, stats.Average.TotalMilliseconds, 2);
    }

    [Fact]
    public void Capture_started_mid_connection_is_handled()
    {
        var s = new Script();
        s.S(900000, 77777, Ack | Psh, 0, Bytes(50));
        var c = s.Connection;
        Assert.True(c.JoinedMidStream);
        Assert.Equal(TcpState.Established, c.ClientState);
        Assert.Equal(Client, c.Client.Address.ToString()); // well-known port 443 is the server
        Assert.Equal(1, s.Events.OfType<TcpEvent>().Single().RelativeSeq);
        s.C(77777, 900050, Ack, 10);
        Assert.Equal(51, s.Events.OfType<TcpEvent>().Last().RelativeAck);
    }

    [Fact]
    public void Window_scaling_is_applied_after_the_handshake()
    {
        byte[] ws7 = [3, 3, 7];
        var s = new Script();
        s.C(1000, 0, Syn, 0, options: ws7);
        s.S(5000, 1001, Syn | Ack, 20, options: ws7);
        s.C(1001, 5001, Ack, 21, win: 502);
        Assert.Equal(502L << 7, s.Events.OfType<TcpEvent>().Last().Window);
    }

    [Fact]
    public void Tls_client_hello_split_over_two_segments_is_reassembled()
    {
        var s = new Script();
        s.Handshake();
        var hello = ProtocolPayloads.TlsClientHello("www.example.com", padTo: 1800);
        s.C(1001, 5001, Ack, 30, hello[..1200]);
        Assert.DoesNotContain(s.Events, e => e.Kind == NetEventKind.TlsClientHello);
        s.C(1001 + 1200, 5001, Ack | Psh, 31, hello[1200..]);
        var client = Assert.IsType<TlsHello>(Assert.IsType<MessageEvent>(Assert.Single(s.Events, e => e.Kind == NetEventKind.TlsClientHello)).Message);
        Assert.Equal("www.example.com", client.ServerName);

        s.S(5001, 1001 + (uint)hello.Length, Ack | Psh, 60, ProtocolPayloads.TlsServerHello());
        Assert.Contains(s.Events, e => e.Kind == NetEventKind.TlsServerHello);
        Assert.Equal("TLS 1.3", s.Connection.TlsVersion);
        Assert.Equal(["h2"], s.Connection.Alpn);
        Assert.Equal("www.example.com", s.Connection.Domain);
        Assert.Contains("tls", s.Connection.Protocols);
    }

    [Fact]
    public void Tls_hello_is_found_even_when_segments_arrive_out_of_order()
    {
        var s = new Script();
        s.Handshake();
        var hello = ProtocolPayloads.TlsClientHello("late.example", padTo: 1800);
        s.C(1001 + 1000, 5001, Ack, 30, hello[1000..]);
        s.C(1001, 5001, Ack, 31, hello[..1000]);
        Assert.Contains(s.Events, e => e.Kind == NetEventKind.TlsClientHello);
    }

    [Fact]
    public void Http_request_and_response_are_rebuilt_from_the_stream()
    {
        var s = new Script();
        const ushort web = 80;
        s.Send(Ipv4Tcp(Client, Server, CPort, web, 1000, 0, Syn), 0);
        s.Send(Ipv4Tcp(Server, Client, web, CPort, 5000, 1001, Syn | Ack), 10);
        s.Send(Ipv4Tcp(Client, Server, CPort, web, 1001, 5001, Ack), 11);
        var request = ProtocolPayloads.Http("GET /a HTTP/1.1\nHost: example.org\n\n");
        s.Send(Ipv4Tcp(Client, Server, CPort, web, 1001, 5001, Ack | Psh, request), 12);
        var response = ProtocolPayloads.Http("HTTP/1.1 200 OK\nContent-Type: text/plain\nContent-Length: 12\n\nhello, world");
        s.Send(Ipv4Tcp(Server, Client, web, CPort, 5001, 1001 + (uint)request.Length, Ack | Psh, response[..40]), 30);
        s.Send(Ipv4Tcp(Server, Client, web, CPort, 5001 + 40, 1001 + (uint)request.Length, Ack | Psh, response[40..]), 31);

        var req = Assert.IsType<HttpMessage>(Assert.IsType<MessageEvent>(Assert.Single(s.Events, e => e.Kind == NetEventKind.HttpRequest)).Message);
        Assert.Equal("GET", req.Method);
        Assert.Equal("example.org", req.Header("host"));
        var resEvent = Assert.IsType<MessageEvent>(Assert.Single(s.Events, e => e.Kind == NetEventKind.HttpResponse));
        var res = Assert.IsType<HttpMessage>(resEvent.Message);
        Assert.Equal(200, res.StatusCode);
        Assert.Equal("hello, world", res.BodyPreview);
        Assert.Equal(6, resEvent.PacketNumbers[0]); // completed by the second response segment
        Assert.Equal("example.org", s.Connection.Domain);
    }

    [Fact]
    public void Dns_answers_name_later_connections_and_time_the_response()
    {
        var s = new Script();
        s.Send(Ipv4Udp(Client, "192.168.1.1", 53000, 53, ProtocolPayloads.DnsQuery(0x55, "www.example.com")), 0);
        var answer = s.Send(Ipv4Udp("192.168.1.1", Client, 53, 53000,
            ProtocolPayloads.DnsResponse(0x55, "www.example.com", cname: "edge.example.net", addresses: [Server])), 12.5);
        var response = Assert.IsType<MessageEvent>(Assert.Single(answer));
        Assert.Equal(TimeSpan.FromMilliseconds(12.5), response.ResponseTime);
        Assert.Equal(1, response.RequestPacket);
        Assert.Equal("www.example.com", s.Engine.Names.Lookup(System.Net.IPAddress.Parse(Server)));

        s.C(1000, 0, Syn, 20);
        var tcp = s.Engine.Connections.OfType<TcpConnection>().Single();
        Assert.Equal("www.example.com", tcp.Domain);
        Assert.Equal("www.example.com", s.Packets[^1].Analysis.Domain);
    }

    [Fact]
    public void Icmp_echo_and_arp_replies_are_matched_to_requests()
    {
        var s = new Script();
        s.Send(Ethernet(0x0800, Ipv4(Client, "9.9.9.9", 1, ProtocolPayloads.IcmpEcho(8, 1, 1))), 0);
        var reply = s.Send(Ethernet(0x0800, Ipv4("9.9.9.9", Client, 1, ProtocolPayloads.IcmpEcho(0, 1, 1))), 15);
        Assert.Equal(TimeSpan.FromMilliseconds(15), Assert.IsType<MessageEvent>(Assert.Single(reply)).ResponseTime);

        s.Send(Ethernet(0x0806, ProtocolPayloads.Arp(1, Client, MacA, "192.168.1.1", new byte[6])), 20);
        var arp = s.Send(Ethernet(0x0806, ProtocolPayloads.Arp(2, "192.168.1.1", MacB, Client, MacA)), 21);
        var arpEvent = Assert.IsType<MessageEvent>(Assert.Single(arp));
        Assert.Equal(NetEventKind.ArpReply, arpEvent.Kind);
        Assert.Equal(TimeSpan.FromMilliseconds(1), arpEvent.ResponseTime);
    }

    [Fact]
    public void Dhcp_dora_produces_four_events()
    {
        var s = new Script();
        s.Send(Ipv4Udp("0.0.0.0", "255.255.255.255", 68, 67, ProtocolPayloads.Dhcp(1, 1, 42)), 0);
        s.Send(Ipv4Udp("192.168.1.1", "255.255.255.255", 67, 68, ProtocolPayloads.Dhcp(2, 2, 42, Client)), 1);
        s.Send(Ipv4Udp("0.0.0.0", "255.255.255.255", 68, 67, ProtocolPayloads.Dhcp(1, 3, 42)), 2);
        s.Send(Ipv4Udp("192.168.1.1", "255.255.255.255", 67, 68, ProtocolPayloads.Dhcp(2, 5, 42, Client)), 3);
        Assert.Equal([NetEventKind.DhcpDiscover, NetEventKind.DhcpOffer, NetEventKind.DhcpRequest, NetEventKind.DhcpAck], s.Kinds);
    }

    [Fact]
    public void Quic_is_reported_once_per_flow()
    {
        var s = new Script();
        s.Send(Ipv4Udp(Client, "142.250.1.1", 50000, 443, ProtocolPayloads.QuicInitial()), 0);
        s.Send(Ipv4Udp("142.250.1.1", Client, 443, 50000, ProtocolPayloads.QuicInitial()), 10);
        s.Send(Ipv4Udp(Client, "142.250.1.1", 50000, 443, [0x41, 1, 2, 3, 4, 5, 6]), 20);
        var quic = Assert.Single(s.Events, e => e.Kind == NetEventKind.QuicDetected);
        Assert.Equal("QUIC v1", s.Engine.Connections.Single().QuicVersion);
        Assert.Equal(TrafficDirection.Outbound, quic.Direction);
    }

    [Fact]
    public void Plain_udp_becomes_a_datagram_event()
    {
        var s = new Script();
        var events = s.Send(Ipv4Udp(Client, "203.0.113.9", 40000, 9999, [1, 2, 3]), 0);
        var udp = Assert.IsType<UdpDatagramEvent>(Assert.Single(events));
        Assert.Equal(3, udp.PayloadLength);
    }

    [Fact]
    public void Events_carry_session_layers_and_increasing_sequence()
    {
        var s = new Script();
        s.Handshake();
        Assert.All(s.Events, e => Assert.NotEqual(Guid.Empty, e.SessionId));
        Assert.Equal(["eth", "ipv4", "tcp"], s.Events[0].Layers);
        Assert.Equal(s.Events.Select(e => e.Sequence).Order(), s.Events.Select(e => e.Sequence));
        Assert.All(s.Events, e => Assert.NotNull(e.Connection));
    }

    [Fact]
    public void Both_directions_share_one_connection_id()
    {
        var a = NetEventEngine.NormalizedId("tcp", new(System.Net.IPAddress.Parse(Client), CPort), new(System.Net.IPAddress.Parse(Server), SPort));
        var b = NetEventEngine.NormalizedId("tcp", new(System.Net.IPAddress.Parse(Server), SPort), new(System.Net.IPAddress.Parse(Client), CPort));
        Assert.Equal(a, b);
    }

    [Fact]
    public async Task Fixture_capture_produces_named_connection_and_complete_lifecycle()
    {
        var pipeline = new DissectionPipeline(BuiltInDissectors.Create());
        var engine = new NetEventEngine(Guid.NewGuid(), streamAnalyzers: BuiltInDissectors.CreateStreamAnalyzers());
        var events = new List<NetEvent>();
        await using var source = PackWhisper.Capture.Files.FilePacketSource.Open(Fixtures.Path("tcp-http-ipv4.pcap"));
        long n = 0;
        await foreach (var raw in source.ReadAsync(CancellationToken.None))
        {
            events.AddRange(engine.Process(pipeline.Decode(raw, ++n)));
        }

        Assert.Contains(events, e => e.Kind == NetEventKind.DnsQuery);
        Assert.Contains(events, e => e.Kind == NetEventKind.TcpHandshakeComplete);
        Assert.Contains(events, e => e.Kind == NetEventKind.HttpRequest);
        Assert.Contains(events, e => e.Kind == NetEventKind.HttpResponse);
        var tcp = engine.Connections.OfType<TcpConnection>().Single();
        Assert.Equal("example.test", tcp.Domain); // from the Host header (the fixture's DNS query has no answer)
        Assert.True(tcp.HandshakeComplete);
    }
}

/// <summary>The scripted fixture with every stage-3 protocol (scripts/fixtures/make_fixtures.py).</summary>
public class ProtocolMixFixtureTests
{
    [Fact]
    public async Task Every_protocol_in_the_mix_produces_its_events()
    {
        var pipeline = new DissectionPipeline(BuiltInDissectors.Create());
        var engine = new NetEventEngine(Guid.NewGuid(), streamAnalyzers: BuiltInDissectors.CreateStreamAnalyzers());
        var events = new List<NetEvent>();
        var packets = new List<PacketInfo>();
        await using var source = PackWhisper.Capture.Files.FilePacketSource.Open(Fixtures.Path("protocol-mix.pcap"));
        long n = 0;
        await foreach (var raw in source.ReadAsync(CancellationToken.None))
        {
            var packet = pipeline.Decode(raw, ++n);
            packets.Add(packet);
            events.AddRange(engine.Process(packet));
        }

        NetEventKind[] expected =
        [
            NetEventKind.ArpRequest, NetEventKind.ArpReply,
            NetEventKind.DhcpDiscover, NetEventKind.DhcpOffer, NetEventKind.DhcpRequest, NetEventKind.DhcpAck,
            NetEventKind.DnsQuery, NetEventKind.DnsResponse,
            NetEventKind.IcmpEchoRequest, NetEventKind.IcmpEchoReply, NetEventKind.IcmpTimeExceeded,
            NetEventKind.TcpSyn, NetEventKind.TcpSynAck, NetEventKind.TcpHandshakeComplete, NetEventKind.TcpRetransmission,
            NetEventKind.TlsClientHello, NetEventKind.TlsServerHello, NetEventKind.TcpReset, NetEventKind.RttSample,
            NetEventKind.QuicDetected,
        ];
        Assert.All(expected, kind => Assert.Contains(events, e => e.Kind == kind));

        var nx = events.OfType<MessageEvent>().Select(e => e.Message).OfType<DnsMessage>().Single(d => d.IsResponse && d.ResponseCode == 3);
        Assert.Equal("missing.example.test", nx.QueryName);
        var tls = engine.Connections.OfType<TcpConnection>().Single();
        Assert.Equal("www.example.test", tls.Domain);
        Assert.Equal("TLS 1.3", tls.TlsVersion);
        Assert.True(tls.WasReset);
        Assert.Contains(packets, p => p.Info.StartsWith("[TCP Retransmission]"));
        Assert.DoesNotContain(packets, p => p.Layers.Any(l => l.ProtocolId == "malformed"));
    }
}
