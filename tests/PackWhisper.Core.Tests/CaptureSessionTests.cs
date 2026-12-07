using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Sources;
using PackWhisper.Dissectors;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Core.Tests;

public class CaptureSessionTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    private static RawPacket[] Packets(int count) => Enumerable.Range(0, count)
        .Select(i => Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "192.0.2.2", 17, Udp(1, 2, [(byte)i]))), secondsOffset: i))
        .ToArray();

    [Fact]
    public async Task Finite_source_completes_and_numbers_packets_from_one()
    {
        var decoded = new List<long>();
        await using var session = new CaptureSession(new MemoryPacketSource(Packets(5)), Pipeline);
        session.PacketDecoded += (_, p) => decoded.Add(p.Number);

        session.Start();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SessionState.Completed, session.State);
        Assert.Equal([1L, 2, 3, 4, 5], decoded);
        Assert.Equal(5, session.Packets.Count);
        Assert.Equal(3, session.Packets.Get(3)!.Number);
    }

    [Fact]
    public async Task Stop_ends_the_session_as_stopped()
    {
        await using var session = new CaptureSession(new EndlessSource(), Pipeline);
        session.Start();
        await Task.Delay(50);

        await session.StopAsync();

        Assert.Equal(SessionState.Stopped, session.State);
        Assert.True(session.Packets.Count > 0);
    }

    [Fact]
    public async Task Pausing_an_offline_source_loses_nothing()
    {
        var source = new MemoryPacketSource(Packets(200));
        await using var session = new CaptureSession(source, Pipeline);
        session.Start();
        session.Pause();
        await Task.Delay(50);
        var whilePaused = session.Packets.Count;
        await Task.Delay(50);
        Assert.Equal(whilePaused, session.Packets.Count); // nothing read while paused

        session.Resume();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(200, session.Packets.Count);
        Assert.Equal(0, session.DroppedWhilePaused);
    }

    [Fact]
    public async Task Failing_source_marks_the_session_failed()
    {
        await using var session = new CaptureSession(new FailingSource(), Pipeline);
        session.Start();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SessionState.Failed, session.State);
        Assert.IsType<IOException>(session.Error);
    }

    [Fact]
    public void Packet_store_returns_ranges_by_number()
    {
        var store = new PacketStore();
        foreach (var (raw, i) in Packets(10).Select((p, i) => (p, i)))
        {
            store.Add(Pipeline.Decode(raw, i + 1));
        }

        Assert.Equal([4L, 5, 6], store.GetRange(4, 3).Select(p => p.Number));
        Assert.Empty(store.GetRange(50, 3));
        Assert.Equal(2, store.GetRange(9, 100).Count);
        Assert.Null(store.Get(11));
    }

    private sealed class EndlessSource : IPacketSource
    {
        public PacketSourceKind Kind => PacketSourceKind.Live;
        public string DisplayName => "endless";
        public bool IsLive => true;
        public SourceProgress? Progress => null;

        public async IAsyncEnumerable<RawPacket> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            while (true)
            {
                await Task.Delay(1, ct);
                yield return Packets(1)[0];
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FailingSource : IPacketSource
    {
        public PacketSourceKind Kind => PacketSourceKind.File;
        public string DisplayName => "broken";
        public bool IsLive => false;
        public SourceProgress? Progress => null;

        public async IAsyncEnumerable<RawPacket> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            yield return Packets(1)[0];
            await Task.Yield();
            throw new IOException("disk gone");
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
