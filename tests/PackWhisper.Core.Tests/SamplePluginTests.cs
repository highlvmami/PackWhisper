using ExampleDissector;
using ExampleResetCounter;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Plugins;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Core.Tests;

public class SamplePluginTests
{
    private static byte[] Message(byte type, ushort sequence, string text) =>
        [1, type, (byte)(sequence >> 8), (byte)sequence, .. System.Text.Encoding.ASCII.GetBytes(text)];

    [Fact]
    public void Sample_dissector_decodes_its_protocol_on_the_example_port()
    {
        var pipeline = new DissectionPipeline(BuiltInDissectors.Create().Append(new MyProtocolDissector()));
        var frame = Ipv4Udp("192.0.2.1", "198.51.100.2", 50000, MyProtocolDissector.Port, Message(1, 258, "hello"));

        var packet = pipeline.Decode(Raw(frame), 1);

        var layer = packet.Layers.Single(l => l.ProtocolId == "myproto");
        Assert.Equal("MyProto v1 request #258", layer.Summary);
        Assert.Contains(layer.Fields, f => f.Key == "myproto.text" && f.Value == "hello");
        Assert.Contains(layer.Fields, f => f.Key == "myproto.sequence" && f.Value == "258");
    }

    [Fact]
    public void Sample_dissector_ignores_other_ports_and_short_payloads()
    {
        var dissector = new MyProtocolDissector();
        var pipeline = new DissectionPipeline(BuiltInDissectors.Create().Append(dissector));

        var other = pipeline.Decode(Raw(Ipv4Udp("192.0.2.1", "198.51.100.2", 50000, 9999, Message(1, 1, "x"))), 1);
        var tiny = pipeline.Decode(Raw(Ipv4Udp("192.0.2.1", "198.51.100.2", 50000, MyProtocolDissector.Port, [1, 2])), 2);

        Assert.DoesNotContain(other.Layers, l => l.ProtocolId == "myproto");
        Assert.DoesNotContain(tiny.Layers, l => l.ProtocolId == "myproto");
    }

    [Fact]
    public void Plugin_catalog_finds_both_samples_in_their_assemblies()
    {
        var catalog = PluginCatalog.Load(
            [typeof(MyProtocolDissector).Assembly, typeof(ResetCounterAnalyzer).Assembly],
            null, new HashSet<string>());

        Assert.Contains(catalog.Entries, e => e.Id == "example.myproto" && e.Kind == PluginKind.Dissector);
        Assert.Contains(catalog.Entries, e => e.Id == "example.reset-counter" && e.Kind == PluginKind.Analyzer);
    }

    [Fact]
    public void Reset_counter_counts_resets_and_forgets_on_reset()
    {
        var analyzer = new ResetCounterAnalyzer();
        Assert.Empty(analyzer.GetInsights());

        var reset = new TcpEvent { Kind = NetEventKind.TcpReset, Timestamp = DateTimeOffset.UnixEpoch };
        analyzer.OnEvent(reset);
        analyzer.OnEvent(reset);
        analyzer.OnEvent(new TcpEvent { Kind = NetEventKind.TcpFin });

        Assert.Equal("2", analyzer.GetInsights().Single().Arguments["count"]);
        analyzer.Reset();
        Assert.Empty(analyzer.GetInsights());
    }
}
