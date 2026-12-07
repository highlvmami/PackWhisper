using PackWhisper.Server.Hubs;

namespace PackWhisper.Server.Tests;

public class UiThrottleTests
{
    [Fact]
    public void Below_budget_everything_is_kept()
    {
        var items = Enumerable.Range(1, 10).ToArray();
        var (kept, skipped) = UiThrottle.Sample(items, 20, _ => false);
        Assert.Equal(items, kept);
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void Important_items_survive_sampling_and_order_is_kept()
    {
        var items = Enumerable.Range(1, 10_000).ToArray();
        var (kept, skipped) = UiThrottle.Sample(items, 500, i => i % 1000 == 0);
        Assert.Equal(500, kept.Count);
        Assert.Equal(9_500, skipped);
        for (var i = 1000; i <= 10_000; i += 1000) Assert.Contains(i, kept);
        Assert.Equal(kept.OrderBy(x => x), kept);
        Assert.Equal(1, kept[0]); // the spread starts at the first item
    }

    [Fact]
    public void Only_important_items_when_they_fill_the_budget()
    {
        var items = Enumerable.Range(1, 100).ToArray();
        var (kept, _) = UiThrottle.Sample(items, 10, i => i > 50);
        Assert.Equal(Enumerable.Range(51, 10), kept);
    }

    [Fact]
    public void Five_thousand_packets_per_second_are_not_sampled()
    {
        // H1 target: 5,000 packets/s = 250 per 50 ms tick, well under the budget.
        Assert.True(5000 * PacketBroadcaster.BatchInterval.TotalSeconds <= UiThrottle.MaxRowsPerTick);
    }
}

public class HubSerializationTests
{
    /// <summary>
    /// Every event of the protocol mix must serialize with the hub's JSON settings: the "events"
    /// message carries IP addresses (ARP, DHCP), and a failure closes the SignalR connection.
    /// </summary>
    [Fact]
    public async Task All_events_of_the_protocol_mix_serialize_for_signalr()
    {
        var pipeline = new PackWhisper.Core.Dissection.DissectionPipeline(PackWhisper.Dissectors.BuiltInDissectors.Create());
        var engine = new PackWhisper.Core.Tracking.NetEventEngine(Guid.NewGuid(), streamAnalyzers: PackWhisper.Dissectors.BuiltInDissectors.CreateStreamAnalyzers());
        var events = new List<PackWhisper.Plugin.Abstractions.NetEvent>();
        await using var source = PackWhisper.Capture.Files.FilePacketSource.Open(PackWhisper.TestSupport.Fixtures.Path("protocol-mix.pcap"));
        long n = 0;
        await foreach (var raw in source.ReadAsync(CancellationToken.None)) events.AddRange(engine.Process(pipeline.Decode(raw, ++n)));

        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        PackWhisper.Server.Hosting.PackWhisperServer.ConfigureJson(options);
        var batch = new PackWhisper.Server.Api.EventBatchDto(Guid.NewGuid(), events.Select(PackWhisper.Server.Api.EventDto.From).ToArray());
        var json = System.Text.Json.JsonSerializer.Serialize(batch, options);
        Assert.Contains("\"ArpRequest\"", json);
        Assert.Contains("\"DhcpAck\"", json);

        var connections = engine.Connections.Select(PackWhisper.Server.Api.ConnectionDto.From).ToArray();
        Assert.NotEmpty(connections);
        System.Text.Json.JsonSerializer.Serialize(new PackWhisper.Server.Api.ConnectionBatchDto(Guid.NewGuid(), connections), options);
    }
}
