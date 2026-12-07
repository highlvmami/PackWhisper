using System.Net;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Dissectors.Tests;

public class EthernetTests
{
    private readonly DissectionPipeline _pipeline = new(BuiltInDissectors.Create());

    [Fact]
    public void Reads_macs_and_ethertype()
    {
        var packet = _pipeline.Decode(Raw(Ethernet(0x0806, new byte[28])), 1);
        var eth = packet.Layers[0];

        Assert.Equal("Ethernet II", eth.DisplayName);
        Assert.Equal("02:00:00:00:00:0b", eth.Fields.Single(f => f.Key == "eth.dst").Value);
        Assert.Equal("02:00:00:00:00:0a", packet.Facts.SourceMac);
        Assert.Equal("0x0806 (ARP)", eth.Fields.Single(f => f.Key == "eth.type").Value);
        Assert.Equal(14, eth.HeaderLength);
    }

    [Fact]
    public void Skips_a_vlan_tag()
    {
        byte[] vlanPayload = [0x00, 0x2A, 0x08, 0x00, .. Ipv4("192.0.2.1", "192.0.2.2", 17, Udp(1, 2, []))];
        var packet = _pipeline.Decode(Raw(Ethernet(0x8100, vlanPayload)), 1);

        Assert.Contains(packet.Layers[0].Fields, f => f.Key == "eth.vlan" && f.Value.StartsWith("VLAN 42"));
        Assert.Equal(18, packet.Layers[0].HeaderLength);
        Assert.Equal("ipv4", packet.Layers[1].ProtocolId);
    }

    [Fact]
    public void Too_short_frame_is_raw_data()
    {
        var packet = _pipeline.Decode(Raw(new byte[10]), 1);
        Assert.Equal(ProtocolIds.Data, packet.Layers.Single().ProtocolId);
    }
}

public class Ipv4Tests
{
    private readonly DissectionPipeline _pipeline = new(BuiltInDissectors.Create());

    [Fact]
    public void Decodes_header_fields()
    {
        var packet = _pipeline.Decode(Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "198.51.100.7", 6, Tcp(1, 2, 0, 0, Syn), ttl: 57))), 1);
        var ip = packet.Layers[1];

        Assert.Equal(IPAddress.Parse("198.51.100.7"), packet.Facts.DestinationAddress);
        Assert.Equal(57, packet.Facts.TimeToLive);
        Assert.Equal("6 (TCP)", ip.Fields.Single(f => f.Key == "ip.proto").Value);
        Assert.Equal("DF", ip.Fields.Single(f => f.Key == "ip.flags").Value);
        // Field offsets are absolute in the frame (needed for hex highlighting, C9).
        Assert.Equal(14 + 12, ip.Fields.Single(f => f.Key == "ip.src").Offset);
    }

    [Fact]
    public void Ethernet_padding_is_not_treated_as_payload()
    {
        // 20 (IP) + 8 (UDP) = 28 bytes inside a frame padded to 60 bytes.
        var ip = Ipv4("192.0.2.1", "192.0.2.2", 17, Udp(1, 2, []));
        byte[] padded = [.. ip, .. new byte[46 - ip.Length]];

        var packet = _pipeline.Decode(Raw(Ethernet(0x0800, padded)), 1);

        Assert.Equal(["eth", "ipv4", "udp"], packet.Layers.Select(l => l.ProtocolId));
        Assert.Equal(0, packet.Facts.PayloadLength);
    }

    [Fact]
    public void Later_fragments_do_not_contain_a_transport_header()
    {
        var packet = _pipeline.Decode(Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "192.0.2.2", 17, new byte[16], flagsFragment: 0x0010))), 1);

        Assert.Equal(["eth", "ipv4", "data"], packet.Layers.Select(l => l.ProtocolId));
        Assert.Equal("128", packet.Layers[1].Fields.Single(f => f.Key == "ip.frag_offset").Value);
    }

    [Fact]
    public void Bad_header_length_stops_gracefully()
    {
        var ip = Ipv4("192.0.2.1", "192.0.2.2", 6, new byte[4]);
        ip[0] = 0x4F; // IHL 60 bytes, but only 24 available

        var packet = _pipeline.Decode(Raw(Ethernet(0x0800, ip)), 1);

        Assert.Equal("ipv4", packet.Layers[^1].ProtocolId);
        Assert.Contains("bad header length", packet.Layers[^1].Summary);
    }
}

public class Ipv6Tests
{
    private readonly DissectionPipeline _pipeline = new(BuiltInDissectors.Create());

    [Fact]
    public void Decodes_addresses_and_hop_limit()
    {
        var packet = _pipeline.Decode(Raw(Ethernet(0x86DD, Ipv6("2001:db8::1", "2001:db8::2", 6, Tcp(1, 2, 0, 0, Syn), 33))), 1);

        Assert.Equal(["eth", "ipv6", "tcp"], packet.Layers.Select(l => l.ProtocolId));
        Assert.Equal("2001:db8::1", packet.Source);
        Assert.Equal(33, packet.Facts.TimeToLive);
        Assert.Equal(6, packet.Facts.IpVersion);
    }

    [Fact]
    public void Walks_extension_headers_to_the_transport_protocol()
    {
        // Hop-by-Hop (next header 0) → UDP. Header: next=17, len=0 (8 bytes), PadN.
        byte[] hopByHop = [17, 0, 1, 4, 0, 0, 0, 0];
        byte[] payload = [.. hopByHop, .. Udp(5353, 5353, [1, 2, 3])];

        var packet = _pipeline.Decode(Raw(Ethernet(0x86DD, Ipv6("fe80::1", "ff02::fb", 0, payload, 1))), 1);
        var ipv6 = packet.Layers[1];

        Assert.Equal(48, ipv6.HeaderLength);
        Assert.Contains(ipv6.Fields, f => f.Key == "ipv6.ext" && f.Value.StartsWith("IPv6 Hop-by-Hop"));
        Assert.Equal(17, packet.Facts.IpProtocolNumber);
        Assert.Equal(5353, packet.Facts.DestinationPort);
    }

    [Fact]
    public void Truncated_header_is_raw_data()
    {
        var packet = _pipeline.Decode(Raw(Ethernet(0x86DD, new byte[20] { 0x60, 0, 0, 0, 0, 0, 6, 64, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })), 1);
        Assert.Equal(["eth", "data"], packet.Layers.Select(l => l.ProtocolId));
    }
}

public class TcpTests
{
    private readonly DissectionPipeline _pipeline = new(BuiltInDissectors.Create());

    private PacketInfo Decode(byte[] segment) =>
        _pipeline.Decode(Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "198.51.100.2", 6, segment))), 1);

    [Theory]
    [InlineData(Syn, TcpFlags.Syn, "[SYN]")]
    [InlineData(Syn | Ack, TcpFlags.Syn | TcpFlags.Ack, "[SYN, ACK]")]
    [InlineData(Ack, TcpFlags.Ack, "[ACK]")]
    [InlineData(Fin | Ack, TcpFlags.Fin | TcpFlags.Ack, "[FIN, ACK]")]
    [InlineData(Rst, TcpFlags.Rst, "[RST]")]
    [InlineData(Psh | Ack, TcpFlags.Psh | TcpFlags.Ack, "[PSH, ACK]")]
    public void Recognises_the_flags(byte raw, TcpFlags expected, string summaryPart)
    {
        var packet = Decode(Tcp(50000, 443, 1, 2, raw));

        Assert.Equal(expected, packet.Facts.TcpFlags);
        Assert.Contains(summaryPart, packet.Info);
    }

    [Fact]
    public void Reads_ports_sequence_and_ack()
    {
        var packet = Decode(Tcp(50000, 443, 4_000_000_000, 77, Ack, window: 512));

        Assert.Equal(50000, packet.Facts.SourcePort);
        Assert.Equal(443, packet.Facts.DestinationPort);
        Assert.Equal(4_000_000_000u, packet.Facts.TcpSequenceNumber);
        Assert.Equal(77u, packet.Facts.TcpAcknowledgmentNumber);
        Assert.Equal(512, packet.Facts.TcpWindow);
        Assert.Equal("50000 → 443 [ACK] Seq=4000000000 Ack=77 Win=512 Len=0", packet.Info);
    }

    [Fact]
    public void Ack_number_is_ignored_when_the_ack_flag_is_off()
    {
        var packet = Decode(Tcp(1, 2, 0, 12345, Syn));
        Assert.Null(packet.Facts.TcpAcknowledgmentNumber);
    }

    [Fact]
    public void Parses_syn_options()
    {
        byte[] options = [2, 4, 0x05, 0xB4, 1, 3, 3, 8, 4, 2, 8, 10, 0, 0, 0, 1, 0, 0, 0, 0];
        var packet = Decode(Tcp(1, 2, 0, 0, Syn, options));
        var opts = packet.Layers.Single(l => l.ProtocolId == "tcp").Fields.Single(f => f.Key == "tcp.options");

        Assert.Equal(1460, packet.Facts.TcpMss);
        Assert.Equal(8, packet.Facts.TcpWindowScale);
        var keys = opts.Children!.Select(c => c.Key).ToArray();
        Assert.Contains("tcp.option.mss", keys);
        Assert.Contains("tcp.option.wscale", keys);
        Assert.Contains("tcp.option.sack_perm", keys);
        Assert.Contains("tcp.option.timestamp", keys);
    }

    [Fact]
    public void Payload_length_and_offset_are_reported()
    {
        var packet = Decode(Tcp(1, 2, 0, 0, Psh | Ack, payload: "hello"u8.ToArray()));

        Assert.Equal(5, packet.Facts.PayloadLength);
        Assert.Equal(14 + 20 + 20, packet.Facts.PayloadOffset);
        Assert.EndsWith("Len=5", packet.Info);
    }

    [Fact]
    public void Flag_children_cover_every_bit()
    {
        var packet = Decode(Tcp(1, 2, 0, 0, Syn | Ack));
        var flags = packet.Layers[2].Fields.Single(f => f.Key == "tcp.flags");

        Assert.Equal(9, flags.Children!.Count);
        Assert.Equal("1", flags.Children.Single(c => c.Key == "tcp.flags.syn").Value);
        Assert.Equal("0", flags.Children.Single(c => c.Key == "tcp.flags.fin").Value);
    }
}

public class UdpTests
{
    [Fact]
    public void Decodes_ports_and_length()
    {
        var pipeline = new DissectionPipeline(BuiltInDissectors.Create());
        var packet = pipeline.Decode(Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "192.0.2.53", 17, Udp(53000, 53, new byte[29])))), 1);

        Assert.Equal("udp", packet.Facts.Transport);
        Assert.Equal(53, packet.Facts.DestinationPort);
        Assert.Equal(29, packet.Facts.PayloadLength);
        Assert.Equal("53000 → 53 Len=29", packet.Layers[2].Summary);
    }
}

public class LoopbackTests
{
    [Fact]
    public void Null_link_type_carries_ipv4()
    {
        var pipeline = new DissectionPipeline(BuiltInDissectors.Create());
        byte[] frame = [2, 0, 0, 0, .. Ipv4("127.0.0.1", "127.0.0.1", 6, Tcp(1, 2, 0, 0, Syn))];

        var packet = pipeline.Decode(Raw(frame, LinkType.Null), 1);

        Assert.Equal(["null", "ipv4", "tcp"], packet.Layers.Select(l => l.ProtocolId));
    }
}
