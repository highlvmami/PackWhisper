using System.Diagnostics;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Sources;
using PackWhisper.Core.Tracking;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Core.Tests;

/// <summary>The capture pipeline (decode, connection tracking, ring buffer) must keep up with a busy network.</summary>
public class ThroughputTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    [Fact]
    public async Task Decoding_and_tracking_keep_up_with_5000_packets_per_second_with_margin()
    {
        const int count = 60_000;
        var packets = Enumerable.Range(0, count).Select(i =>
            Raw(Ipv4Tcp($"10.0.{(i % 200) / 100}.{i % 100 + 1}", "93.184.216.34", (ushort)(40000 + i % 2000), 443, (uint)i, 0, Psh | Ack, new byte[200]), secondsOffset: i / 5000)).ToArray();

        await using var session = new CaptureSession(new MemoryPacketSource(packets), Pipeline,
            id => new NetEventEngine(id, new LocalAddressPolicy(), []), RingBufferLimits.Default);
        var clock = Stopwatch.StartNew();
        session.Start();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(60));
        clock.Stop();

        var perSecond = count / clock.Elapsed.TotalSeconds;
        Assert.Equal(SessionState.Completed, session.State);
        Assert.Equal(count, session.Packets.Count);
        // Target is 5,000 packets per second; require twice that so a slow CI machine still passes (a debug build on a laptop manages about 19,000).
        Assert.True(perSecond > 10_000, $"Only {perSecond:F0} packets per second");
    }
}
