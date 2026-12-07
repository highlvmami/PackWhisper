using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Core.Tests;

public class DissectionPipelineTests
{
    private readonly DissectionPipeline _pipeline = new(BuiltInDissectors.Create());

    [Fact]
    public void Ethernet_ipv4_tcp_chain_produces_three_layers_and_facts()
    {
        var frame = Ethernet(0x0800, Ipv4("192.0.2.1", "198.51.100.2", 6, Tcp(50000, 443, 100, 0, Syn)));

        var packet = _pipeline.Decode(Raw(frame), 1);

        Assert.Equal(["eth", "ipv4", "tcp"], packet.Layers.Select(l => l.ProtocolId));
        Assert.Equal("TCP", packet.Protocol);
        Assert.Equal("192.0.2.1", packet.Source);
        Assert.Equal("198.51.100.2", packet.Destination);
        Assert.Equal(TcpFlags.Syn, packet.Facts.TcpFlags);
        Assert.Contains("[SYN]", packet.Info);
    }

    [Fact]
    public void Unknown_payload_becomes_a_data_layer()
    {
        var frame = Ethernet(0x0800, Ipv4("192.0.2.1", "198.51.100.2", 6, Tcp(1, 2, 0, 0, Psh | Ack, payload: [1, 2, 3, 4])));

        var packet = _pipeline.Decode(Raw(frame), 1);

        var data = packet.Layers[^1];
        Assert.Equal(ProtocolIds.Data, data.ProtocolId);
        Assert.Equal(4, data.TotalLength);
        Assert.Equal("TCP", packet.Protocol); // "Data" never wins the protocol column
    }

    [Fact]
    public void Unknown_ethertype_is_shown_as_data_after_ethernet()
    {
        var packet = _pipeline.Decode(Raw(Ethernet(0x88B5, new byte[30])), 1);

        Assert.Equal(["eth", "data"], packet.Layers.Select(l => l.ProtocolId));
        Assert.Equal("02:00:00:00:00:0a", packet.Source); // falls back to MAC when there is no IP
    }

    [Fact]
    public void Unsupported_link_type_is_raw_data()
    {
        var packet = _pipeline.Decode(Raw([1, 2, 3], (LinkType)147), 1);

        Assert.Single(packet.Layers);
        Assert.Equal(ProtocolIds.Data, packet.Layers[0].ProtocolId);
    }

    [Fact]
    public void A_throwing_plugin_does_not_break_decoding()
    {
        Exception? reported = null;
        var pipeline = new DissectionPipeline(
            [new EthernetDissector(), new ThrowingDissector()],
            (_, ex) => reported = ex);

        var packet = pipeline.Decode(Raw(Ethernet(0x0800, new byte[40])), 7);

        Assert.Equal(7, packet.Number);
        Assert.Equal("malformed", packet.Layers[^1].ProtocolId);
        Assert.IsType<InvalidOperationException>(reported);
    }

    [Fact]
    public void Higher_priority_dissector_wins()
    {
        var pipeline = new DissectionPipeline([new EthernetDissector(), new Ipv4Dissector(), new FakeIpv4(priority: 10)]);

        var packet = pipeline.Decode(Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "192.0.2.2", 17, Udp(1, 2, [])))), 1);

        Assert.Equal("fake", packet.Layers[1].DisplayName);
    }

    [Fact]
    public void Raw_ip_link_type_detects_ipv6_from_the_version_nibble()
    {
        var packet = _pipeline.Decode(Raw(Ipv6("2001:db8::1", "2001:db8::2", 17, Udp(1000, 53, [0xAA])), LinkType.Raw), 1);

        Assert.Equal(["ipv6", "udp", "data"], packet.Layers.Select(l => l.ProtocolId));
        Assert.Equal(6, packet.Facts.IpVersion);
    }

    private sealed class ThrowingDissector : IProtocolDissector
    {
        public DissectorDescriptor Descriptor { get; } = new("test.throw", "Throw", "1.0", [ProtocolIds.Ipv4]);
        public bool CanDissect(DissectionContext context) => true;
        public DissectionResult Dissect(DissectionContext context) => throw new InvalidOperationException("bug");
    }

    private sealed class FakeIpv4(int priority) : IProtocolDissector
    {
        public DissectorDescriptor Descriptor { get; } = new("test.fake", "fake", "1.0", [ProtocolIds.Ipv4], priority);
        public bool CanDissect(DissectionContext context) => true;
        public DissectionResult Dissect(DissectionContext context) =>
            DissectionResult.Final(new ProtocolLayer("ipv4", "fake", context.Offset, 20, context.Length, "", []));
    }
}
