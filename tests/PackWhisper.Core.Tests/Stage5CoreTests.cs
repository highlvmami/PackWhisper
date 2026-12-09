using System.Net;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Sources;
using PackWhisper.Core.Tracking;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Core.Tests;

/// <summary>Ring buffer (A6), bookmarks (G4) and process mapping in the tracker (A5).</summary>
public class Stage5CoreTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    private static PacketInfo Packet(long number, int payload = 1) =>
        Pipeline.Decode(Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "192.0.2.2", 17, Udp(1, 2, new byte[payload]))), secondsOffset: (int)number), number);

    [Fact]
    public void Ring_buffer_drops_the_oldest_packets_over_the_packet_limit()
    {
        var store = new PacketStore(new RingBufferLimits(0, 3));
        for (var n = 1; n <= 5; n++) store.Add(Packet(n));

        Assert.Equal(3, store.Count);
        Assert.Equal(2, store.Evicted);
        Assert.Equal(3, store.FirstNumber);
        Assert.Null(store.Get(2));
        Assert.Equal([3L, 4, 5], store.GetRange(1, 10).Select(p => p.Number));
        Assert.Equal([4L, 5], store.GetRange(4, 10).Select(p => p.Number));
    }

    [Fact]
    public void Ring_buffer_respects_the_memory_limit_and_keeps_counting()
    {
        var sample = Packet(1, 1000);
        sample.DropFields(); // stored packets have no field trees
        var one = PacketStore.EstimateMemory(sample);
        var store = new PacketStore(new RingBufferLimits(one * 4, 0));
        for (var n = 1; n <= 100; n++) store.Add(Packet(n, 1000));

        Assert.Equal(4, store.Count);
        Assert.True(store.MemoryBytes <= one * 4);
        Assert.Equal(96, store.Evicted);
        Assert.Equal(100, store.Snapshot()[^1].Number);
        Assert.True(store.CapturedBytes > store.MemoryBytes); // CapturedBytes counts evicted packets too
    }

    [Fact]
    public void Ring_buffer_keeps_working_after_compaction_and_limit_changes()
    {
        var store = new PacketStore(new RingBufferLimits(0, 10));
        for (var n = 1; n <= 20_000; n++) store.Add(Packet(n));
        Assert.Equal([19_991L, 19_992], store.GetRange(19_991, 2).Select(p => p.Number));

        store.SetLimits(new RingBufferLimits(0, 2));
        Assert.Equal([19_999L, 20_000], store.Snapshot().Select(p => p.Number));

        store.SetLimits(RingBufferLimits.Unlimited);
        store.Add(Packet(20_001));
        Assert.Equal(3, store.Count);
    }

    [Fact]
    public void A_single_packet_bigger_than_the_limit_is_still_kept()
    {
        var store = new PacketStore(new RingBufferLimits(10, 0));
        store.Add(Packet(1, 500));
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public async Task Session_drops_events_of_evicted_packets()
    {
        var raws = Enumerable.Range(0, 50).Select(i => Raw(Ipv4Udp("192.0.2.1", "192.0.2.2", (ushort)(1000 + i), 9, [1]), secondsOffset: i)).ToArray();
        await using var session = new CaptureSession(new MemoryPacketSource(raws), Pipeline, id => new NetEventEngine(id), new RingBufferLimits(0, 10));
        session.Start();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(10, session.Packets.Count);
        Assert.All(session.Events.Snapshot(), e => Assert.True(e.PacketNumbers[^1] >= 41));
        Assert.True(session.Events.Evicted > 0);
        // Absolute positions: asking from 0 returns what is left.
        Assert.Equal(session.Events.Count, session.Events.Query(0, 1000).Count);
    }

    [Fact]
    public void Event_store_positions_stay_absolute_after_eviction()
    {
        var store = new EventStore(capacity: 3);
        store.AddRange(Enumerable.Range(1, 5).Select(i => new UdpDatagramEvent { Kind = NetEventKind.UdpDatagram, Sequence = i, PacketNumbers = [i] }));

        Assert.Equal(2, store.Evicted);
        Assert.Equal([3L, 4, 5], store.Query(0, 10).Select(e => e.Sequence));
        Assert.Equal([4L, 5], store.Query(3, 10).Select(e => e.Sequence));
    }

    [Fact]
    public void Bookmarks_are_one_per_target_and_notes_are_updated()
    {
        var store = new BookmarkStore();
        var changes = 0;
        store.Changed += () => changes++;

        var first = store.Set(BookmarkTarget.Packet, "5", " handshake ");
        var second = store.Set(BookmarkTarget.Packet, "5", "SYN here");
        store.Set(BookmarkTarget.Connection, "tcp:1", null);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("SYN here", store.Find(BookmarkTarget.Packet, "5")!.Note);
        Assert.Equal(2, store.Count);
        Assert.True(store.Remove(first.Id));
        Assert.False(store.Remove(Guid.NewGuid()));
        Assert.Equal(4, changes);
        Assert.Equal(Bookmark.MaxNoteLength, store.Set(BookmarkTarget.Packet, "1", new string('x', 10_000)).Note.Length);
    }

    [Fact]
    public async Task Packet_comments_from_a_file_become_notes()
    {
        var raw = Raw(Ipv4Udp("192.0.2.1", "192.0.2.2", 1, 2, [1])) with { Comment = "look here" };
        await using var session = new CaptureSession(new MemoryPacketSource([raw]), Pipeline);
        session.Start();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("look here", session.Bookmarks.Find(BookmarkTarget.Packet, "1")!.Note);
    }

    private sealed class FakeResolver(Func<int, ProcessRef?> answer) : IProcessResolver
    {
        public int Calls { get; private set; }

        public ProcessRef? Resolve(string transport, IPEndPoint local)
        {
            Calls++;
            return local.Address.ToString() == "192.168.1.20" ? answer(Calls) : null;
        }
    }

    private static NetEventEngine Engine(IProcessResolver? resolver) =>
        new(Guid.NewGuid(), new LocalAddressPolicy([IPAddress.Parse("192.168.1.20")]), processes: resolver);

    [Fact]
    public void Connections_get_their_application_and_events_carry_it()
    {
        var resolver = new FakeResolver(_ => new ProcessRef(1234, "chrome"));
        var engine = Engine(resolver);
        var events = engine.Process(Pipeline.Decode(RawAt(Ipv4Tcp("192.168.1.20", "93.184.216.34", 50000, 443, 1, 0, 0x02), 0), 1));

        var c = Assert.Single(engine.Connections);
        Assert.Equal("chrome", c.Process!.Name);
        Assert.All(events, e => Assert.Equal(1234, e.Process!.ProcessId));

        engine.Process(Pipeline.Decode(RawAt(Ipv4Tcp("93.184.216.34", "192.168.1.20", 443, 50000, 1, 2, 0x12), 10), 2));
        Assert.Equal(1, resolver.Calls); // known: no more lookups
    }

    [Fact]
    public void Lookup_is_retried_until_the_table_knows_the_socket_then_gives_up()
    {
        var late = Engine(new FakeResolver(call => call < 3 ? null : new ProcessRef(7, "curl")));
        for (var i = 0; i < 3; i++)
        {
            late.Process(Pipeline.Decode(RawAt(Ipv4Udp("192.168.1.20", "192.0.2.53", 5353, 53, [1]), i * 10), i + 1));
        }

        Assert.Equal("curl", Assert.Single(late.Connections).Process!.Name);

        var never = Engine(new FakeResolver(_ => null));
        never.Process(Pipeline.Decode(RawAt(Ipv4Udp("192.168.1.20", "192.0.2.53", 5353, 53, [1]), 0), 1));
        Assert.False(Assert.Single(never.Connections).ProcessUnknown);
        never.Process(Pipeline.Decode(RawAt(Ipv4Udp("192.168.1.20", "192.0.2.53", 5353, 53, [1]), 6000), 2));
        Assert.True(Assert.Single(never.Connections).ProcessUnknown);
    }

    [Fact]
    public void Without_a_resolver_connections_are_unknown_right_away()
    {
        var engine = Engine(null);
        engine.Process(Pipeline.Decode(RawAt(Ipv4Udp("192.168.1.20", "192.0.2.53", 5353, 53, [1]), 0), 1));
        var c = Assert.Single(engine.Connections);
        Assert.Null(c.Process);
        Assert.True(c.ProcessUnknown);
    }
}
