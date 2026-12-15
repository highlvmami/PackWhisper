using System.Text;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Dissectors;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Dissectors.Tests;

public class Stage16DissectorTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    private static PacketInfo Decode(byte[] frame, LinkType link = LinkType.Ethernet) => Pipeline.Decode(Raw(frame, link), 1);

    private static byte[] Text(string s) => Encoding.ASCII.GetBytes(s);

    private static PacketInfo TcpPayload(ushort dstPort, byte[] payload, ushort srcPort = 50000) =>
        Decode(Ipv4Tcp("192.0.2.10", "198.51.100.20", srcPort, dstPort, 1000, 1, 0x18, payload));

    private static PacketInfo UdpPayload(ushort dstPort, byte[] payload, ushort srcPort = 50000) =>
        Decode(Ipv4Udp("192.0.2.10", "198.51.100.20", srcPort, dstPort, payload));

    [Fact]
    public void Sip_invite_shows_call_id()
    {
        var p = UdpPayload(5060, Text("INVITE sip:bob@example.test SIP/2.0\r\nVia: SIP/2.0/UDP 192.0.2.10\r\nCall-ID: abc123\r\nCSeq: 1 INVITE\r\n\r\n"));
        Assert.Equal("SIP", p.Protocol);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "sip.call-id" && f.Value == "abc123");
    }

    [Fact]
    public void Rtsp_is_told_apart_from_sip()
    {
        var p = TcpPayload(554, Text("DESCRIBE rtsp://cam.example.test/stream RTSP/1.0\r\nCSeq: 2\r\n\r\n"));
        Assert.Equal("RTSP", p.Protocol);
    }

    [Fact]
    public void Ntp_client_request_is_decoded()
    {
        var d = new byte[48];
        d[0] = 0x23; // version 4, mode 3 (client)
        var p = UdpPayload(123, d);
        Assert.Equal("NTP", p.Protocol);
        Assert.Contains("client", p.Info);
    }

    [Fact]
    public void Snmp_v2c_community_and_pdu()
    {
        byte[] snmp = [0x30, 0x1D, 0x02, 0x01, 0x01, 0x04, 0x06, (byte)'p', (byte)'u', (byte)'b', (byte)'l', (byte)'i', (byte)'c', 0xA0, 0x10, 0x02, 0x01, 0x01, 0x02, 0x01, 0x00, 0x02, 0x01, 0x00, 0x30, 0x05, 0x30, 0x03, 0x06, 0x01, 0x2B];
        var p = UdpPayload(161, snmp);
        Assert.Equal("SNMP", p.Protocol);
        Assert.Contains("v2c", p.Info);
        Assert.Contains("GetRequest", p.Info);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "snmp.community" && f.Value.StartsWith("public", StringComparison.Ordinal));
    }

    [Fact]
    public void Syslog_priority_is_split_into_facility_and_severity()
    {
        var p = UdpPayload(514, Text("<34>Oct 11 22:14:15 host su: failed login"));
        Assert.Equal("Syslog", p.Protocol);
        Assert.Contains("Critical", p.Info);
        Assert.Contains("auth", p.Info);
    }

    [Fact]
    public void Ftp_password_is_hidden_on_screen()
    {
        var p = TcpPayload(21, Text("PASS secret123\r\n"));
        Assert.Equal("FTP", p.Protocol);
        Assert.DoesNotContain("secret123", p.Info);
        Assert.DoesNotContain(p.Layers[^1].Fields, f => f.Value.Contains("secret123", StringComparison.Ordinal));
    }

    [Fact]
    public void Smtp_and_imap_commands()
    {
        Assert.Equal("SMTP", TcpPayload(25, Text("EHLO client.example.test\r\n")).Protocol);
        var imap = TcpPayload(143, Text("a001 LOGIN alice hunter2\r\n"));
        Assert.Equal("IMAP", imap.Protocol);
        Assert.DoesNotContain("hunter2", imap.Info);
    }

    [Fact]
    public void Telnet_negotiation_is_named_and_text_is_not_shown()
    {
        var p = TcpPayload(23, [0xFF, 0xFD, 0x01]);
        Assert.Equal("Telnet", p.Protocol);
        Assert.Contains("DO Echo", p.Info);
        Assert.DoesNotContain("password", TcpPayload(23, Text("password: hunter2")).Info);
    }

    [Fact]
    public void Tftp_read_request_has_the_file_name()
    {
        var p = UdpPayload(69, [0, 1, .. Text("boot.img"), 0, .. Text("octet"), 0]);
        Assert.Equal("TFTP", p.Protocol);
        Assert.Contains("boot.img", p.Info);
    }

    [Fact]
    public void Ssh_banner_is_shown()
    {
        var p = TcpPayload(22, Text("SSH-2.0-OpenSSH_9.6\r\n"));
        Assert.Equal("SSH", p.Protocol);
        Assert.Contains("OpenSSH_9.6", p.Info);
    }

    [Fact]
    public void Bgp_open_and_keepalive()
    {
        var header = Enumerable.Repeat((byte)0xFF, 16).ToArray();
        byte[] keepalive = [.. header, 0, 19, 4];
        Assert.Contains("KEEPALIVE", TcpPayload(179, keepalive).Info);
        byte[] open = [.. header, 0, 29, 1, 4, 0xFD, 0xE8, 0, 90, 10, 0, 0, 1, 0];
        var p = TcpPayload(179, open);
        Assert.Equal("BGP", p.Protocol);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "bgp.as" && f.Value == "65000");
    }

    [Fact]
    public void Ospf_hello_over_ip_protocol_89()
    {
        var ospf = new byte[44];
        ospf[0] = 2; ospf[1] = 1; ospf[5] = 1; ospf[6] = 1; ospf[7] = 1;
        var p = Decode(Ethernet(0x0800, Ipv4("192.0.2.1", "224.0.0.5", 89, ospf)));
        Assert.Equal("OSPF", p.Protocol);
        Assert.Contains("Hello", p.Info);
    }

    [Fact]
    public void Radius_access_request()
    {
        var d = new byte[20];
        d[0] = 1; d[1] = 7; d[3] = 20;
        var p = UdpPayload(1812, d);
        Assert.Equal("RADIUS", p.Protocol);
        Assert.Contains("Access-Request", p.Info);
    }

    [Fact]
    public void Ldap_bind_request()
    {
        byte[] bind = [0x30, 0x0C, 0x02, 0x01, 0x01, 0x60, 0x07, 0x02, 0x01, 0x03, 0x04, 0x00, 0x80, 0x00];
        var p = TcpPayload(389, bind);
        Assert.Equal("LDAP", p.Protocol);
        Assert.Contains("bindRequest", p.Info);
    }

    [Fact]
    public void Mqtt_publish_shows_the_topic()
    {
        byte[] publish = [0x30, 0x0A, 0, 5, (byte)'a', (byte)'/', (byte)'b', (byte)'/', (byte)'c', 0x68, 0x69, 0x21];
        var p = TcpPayload(1883, publish);
        Assert.Equal("MQTT", p.Protocol);
        Assert.Contains("a/b/c", p.Info);
    }

    [Fact]
    public void Coap_get_and_modbus_function()
    {
        var coap = UdpPayload(5683, [0x40, 0x01, 0x12, 0x34]);
        Assert.Equal("CoAP", coap.Protocol);
        Assert.Contains("GET", coap.Info);
        var modbus = TcpPayload(502, [0, 1, 0, 0, 0, 6, 1, 3, 0, 0, 0, 10]);
        Assert.Equal("Modbus/TCP", modbus.Protocol);
        Assert.Contains("Read Holding Registers", modbus.Info);
    }

    [Fact]
    public void Wireguard_handshake_initiation_by_size()
    {
        var d = new byte[148];
        d[0] = 1;
        Assert.Equal("WireGuard", UdpPayload(51820, d).Protocol);
        Assert.NotEqual("WireGuard", UdpPayload(51820, new byte[100]).Protocol);
    }

    [Fact]
    public void Gre_carries_an_inner_ipv4_packet()
    {
        var inner = Ipv4Udp("10.0.0.1", "10.0.0.2", 1000, 2000, [1, 2, 3]);
        var gre = new byte[] { 0, 0, 0x08, 0x00 }.Concat(inner.Skip(14)).ToArray();
        var p = Decode(Ethernet(0x0800, Ipv4("192.0.2.1", "192.0.2.2", 47, gre)));
        Assert.Contains(p.Layers, l => l.ProtocolId == "gre");
        Assert.Contains(p.Layers, l => l.ProtocolId == "udp");
    }

    [Fact]
    public void Vxlan_carries_an_inner_ethernet_frame()
    {
        var inner = Ipv4Udp("10.0.0.1", "10.0.0.2", 1000, 2000, [1, 2, 3]);
        var p = UdpPayload(4789, [0x08, 0, 0, 0, 0, 0, 0x2A, 0, .. inner]);
        Assert.Contains(p.Layers, l => l.ProtocolId == "vxlan");
        Assert.Equal(2, p.Layers.Count(l => l.ProtocolId == "eth"));
    }

    [Fact]
    public void Lldp_announcement_has_the_system_name()
    {
        byte[] tlvs =
        [
            0x02, 0x07, 0x04, 0x02, 0, 0, 0, 0, 0x01,          // chassis id (MAC)
            0x04, 0x03, 0x07, (byte)'g', (byte)'1',            // port id
            0x06, 0x02, 0x00, 0x78,                            // ttl 120
            0x0A, 0x05, (byte)'s', (byte)'w', (byte)'-', (byte)'1', (byte)'0', // system name
            0x00, 0x00,
        ];
        var p = Decode(Ethernet(0x88CC, tlvs, MacA, [0x01, 0x80, 0xC2, 0, 0, 0x0E]));
        Assert.Equal("LLDP", p.Protocol);
        Assert.Contains("sw-10", p.Info);
    }

    [Fact]
    public void Spanning_tree_bpdu_over_llc()
    {
        var bpdu = new byte[35];
        bpdu[2] = 0; bpdu[3] = 0;
        var frame = Ethernet((ushort)(3 + bpdu.Length), [0x42, 0x42, 0x03, .. bpdu], MacA, [0x01, 0x80, 0xC2, 0, 0, 0]);
        var p = Decode(frame);
        Assert.Equal("STP", p.Protocol);
        Assert.Contains("Configuration", p.Info);
    }

    [Fact]
    public void Igmp_v2_report_names_the_group()
    {
        var p = Decode(Ethernet(0x0800, Ipv4("192.0.2.5", "224.0.0.22", 2, [0x16, 0, 0, 0, 239, 1, 2, 3])));
        Assert.Equal("IGMP", p.Protocol);
        Assert.Contains("239.1.2.3", p.Info);
    }

    [Fact]
    public void Wifi_beacon_shows_the_network_name()
    {
        var frame = new List<byte> { 0x80, 0x00, 0, 0 };
        frame.AddRange(Enumerable.Repeat((byte)0xFF, 6));
        frame.AddRange([2, 0, 0, 0, 0, 1, 2, 0, 0, 0, 0, 1, 0, 0]);
        frame.AddRange(new byte[8]);
        frame.AddRange([0x64, 0x00, 0x11, 0x04]);
        frame.AddRange([0, 4, (byte)'H', (byte)'o', (byte)'m', (byte)'e', 3, 1, 6]);
        var p = Decode(frame.ToArray(), LinkType.Ieee80211);
        Assert.Equal("802.11", p.Protocol);
        Assert.Contains("Beacon Home", p.Info);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "wlan.channel" && f.Value == "6");
    }

    [Fact]
    public void Radiotap_header_is_skipped()
    {
        var frame = new byte[] { 0, 0, 8, 0, 0, 0, 0, 0, 0xD4, 0, 0, 0, 2, 0, 0, 0, 0, 1 };
        var p = Decode(frame, LinkType.Radiotap);
        Assert.Equal(["radiotap", "ieee80211"], p.Layers.Select(l => l.ProtocolId).ToArray());
    }

    [Fact]
    public void Bluetooth_hci_event_and_usb_request()
    {
        Assert.Contains("Command Complete", Decode([4, 0x0E, 4, 1, 0x03, 0x0C, 0], LinkType.BluetoothHciH4).Info);
        var urb = new byte[48];
        urb[8] = (byte)'S'; urb[9] = 3; urb[10] = 0x81; urb[11] = 4; urb[36] = 64;
        var usb = Decode(urb, LinkType.UsbLinux);
        Assert.Equal("USB", usb.Protocol);
        Assert.Contains("Bulk", usb.Info);
        Assert.Contains("IN", usb.Info);
    }

    [Fact]
    public void Http2_preface_and_settings_frame_are_recognised()
    {
        byte[] preface = [.. Text("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"), 0, 0, 0, 4, 0, 0, 0, 0, 0];
        var p = TcpPayload(8080, preface);
        Assert.Equal("HTTP/2", p.Protocol);
        Assert.Contains("SETTINGS", p.Info);
    }

    [Fact]
    public void Grpc_headers_are_decoded_with_static_table_names()
    {
        // HEADERS frame: :method POST (0x83), :scheme http (0x86), :path "/svc/M" literal, content-type: application/grpc
        byte[] block = [0x83, 0x86, 0x44, 0x06, .. Text("/svc/M"), 0x5F, 0x10, .. Text("application/grpc")];
        byte[] frame = [0, 0, (byte)block.Length, 1, 4, 0, 0, 0, 1, .. block];
        var p = TcpPayload(50051, frame);
        Assert.Equal("gRPC", p.Protocol);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "http2.header" && f.Value == ":method=POST");
    }

    [Fact]
    public void Websocket_text_frame_unmasked()
    {
        var p = TcpPayload(8080, [0x81, 0x05, .. Text("hello")]);
        Assert.Equal("WebSocket", p.Protocol);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "websocket.text" && f.Value == "hello");
    }
}

public class TlsCertificateTests
{
    private static byte[] Record(byte type, byte[] body) => [type, 3, 3, (byte)(body.Length >> 8), (byte)body.Length, .. body];

    private static byte[] Handshake(byte type, byte[] body) => [type, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body];

    [Fact]
    public void Server_flight_yields_hello_cipher_and_certificate_details()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=test.example", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san = new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder();
        san.AddDnsName("test.example");
        request.CertificateExtensions.Add(san.Build());
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(5));
        var der = cert.RawData;

        // ServerHello: version 1.2, random, empty session id, cipher 0xC02F (ECDHE-RSA-AES128-GCM-SHA256), compression 0.
        byte[] serverHello = [3, 3, .. new byte[32], 0, 0xC0, 0x2F, 0];
        var certMessage = new byte[] { (byte)((der.Length + 3) >> 16), (byte)((der.Length + 3) >> 8), (byte)(der.Length + 3), (byte)(der.Length >> 16), (byte)(der.Length >> 8), (byte)der.Length }.Concat(der).ToArray();
        var flight = Record(22, [.. Handshake(2, serverHello), .. Handshake(11, certMessage), .. Handshake(14, [])]);

        var parser = new TlsStreamAnalyzer().CreateParser();
        var messages = parser.Feed(false, flight);
        Assert.Contains(messages, m => m is PackWhisper.Plugin.Abstractions.TlsHello { IsClientHello: false } h && h.CipherSuites[0].Contains("ECDHE_RSA", StringComparison.Ordinal));
        var info = Assert.Single(messages.OfType<PackWhisper.Plugin.Abstractions.TlsCertificateInfo>());
        Assert.Equal("CN=test.example", info.Subject);
        Assert.True(info.SelfSigned);
        Assert.Equal(2048, info.KeySize);
        Assert.Contains("test.example", info.Names);
        Assert.InRange((info.NotAfter - DateTimeOffset.UtcNow).TotalDays, 4, 6);
    }
}
