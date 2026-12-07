using System.Buffers.Binary;
using System.Net;
using PackWhisper.Capture.Files;
using PackWhisper.Capture.Live;
using PackWhisper.Capture.Processes;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Capture.Tests;

/// <summary>Export (A3), pcapng comments (P11), session files (G4), capture filters (A4), socket tables (A5).</summary>
public class Stage5CaptureTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    private static async Task<List<RawPacket>> ReadBack(Stream stream)
    {
        stream.Position = 0;
        await using var source = new FilePacketSource(stream, "x");
        var list = new List<RawPacket>();
        await foreach (var p in source.ReadAsync(CancellationToken.None)) list.Add(p);
        return list;
    }

    private static async Task<List<RawPacket>> Fixture(string name)
    {
        await using var source = FilePacketSource.Open(Fixtures.Path(name));
        var list = new List<RawPacket>();
        await foreach (var p in source.ReadAsync(CancellationToken.None)) list.Add(p);
        return list;
    }

    [Theory]
    [InlineData(ExportFormat.Pcap)]
    [InlineData(ExportFormat.PcapNg)]
    public async Task Export_round_trips_bytes_and_timestamps(ExportFormat format)
    {
        var original = await Fixture("tcp-http-ipv4.pcap");
        var file = new MemoryStream();
        var written = CaptureExporter.Write(file, original.Select(p => new ExportItem(p)).ToArray(), format);

        var back = await ReadBack(file);
        Assert.Equal(original.Count, written);
        Assert.Equal(original.Count, back.Count);
        for (var i = 0; i < original.Count; i++)
        {
            Assert.Equal(original[i].Data, back[i].Data);
            Assert.Equal(original[i].LinkType, back[i].LinkType);
            Assert.Equal(original[i].Timestamp.ToUnixTimeMilliseconds(), back[i].Timestamp.ToUnixTimeMilliseconds());
        }
    }

    [Fact]
    public async Task Pcapng_export_keeps_notes_as_packet_comments()
    {
        var packets = await Fixture("tcp-http-ipv4.pcap");
        var file = new MemoryStream();
        CaptureExporter.Write(file, packets.Select((p, i) => new ExportItem(p, i == 1 ? "SYN: el sıkışma başlıyor" : null)).ToArray(), ExportFormat.PcapNg, "test");

        var back = await ReadBack(file);
        Assert.Equal("SYN: el sıkışma başlıyor", back[1].Comment);
        Assert.Null(back[0].Comment);
    }

    [Fact]
    public async Task Mixed_link_types_need_pcapng()
    {
        var mixed = new[]
        {
            new ExportItem(Raw(Ipv4Udp("192.0.2.1", "192.0.2.2", 1, 2, [1]))),
            new ExportItem(Raw(Ipv4("192.0.2.1", "192.0.2.2", 17, Udp(1, 2, [1])), LinkType.Raw)),
        };

        var error = Assert.Throws<CaptureFileException>(() => CaptureExporter.Write(new MemoryStream(), mixed, ExportFormat.Pcap));
        Assert.Equal(CaptureExporter.MixedLinkTypes, error.Code);

        var file = new MemoryStream();
        CaptureExporter.Write(file, mixed, ExportFormat.PcapNg);
        var back = await ReadBack(file);
        Assert.Equal([LinkType.Ethernet, LinkType.Raw], back.Select(p => p.LinkType));
    }

    [Fact]
    public void Pcapng_blocks_are_well_formed()
    {
        var file = new MemoryStream();
        using (var w = new PcapNgWriter(file, "PackWhisper test", "comment"))
        {
            w.Write(Raw([1, 2, 3]), "odd length note");
        }

        var bytes = file.ToArray();
        Assert.Equal(0, bytes.Length % 4);
        // Walk the blocks: each starts and ends with the same total length.
        var at = 0;
        var types = new List<uint>();
        while (at < bytes.Length)
        {
            var type = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4));
            Assert.Equal((uint)length, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + length - 4)));
            types.Add(type);
            at += length;
        }

        Assert.Equal([0x0A0D0D0Au, 1u, 6u], types);
    }

    [Fact]
    public async Task Session_file_round_trips_packets_bookmarks_and_renumbers_after_eviction()
    {
        var raws = await Fixture("tcp-http-ipv4.pcap");
        var packets = raws.Select((r, i) => Pipeline.Decode(r, i + 101)).ToList(); // as if 100 packets were evicted
        var bookmarks = new BookmarkStore();
        bookmarks.Set(BookmarkTarget.Packet, "103", "handshake");
        bookmarks.Set(BookmarkTarget.Packet, "50", "already dropped");
        bookmarks.Set(BookmarkTarget.Connection, "tcp:a-b", "web");

        var file = new MemoryStream();
        SessionFile.Write(file, packets, bookmarks.List(), "Wi-Fi", "live", "tcp port 80", 100);
        file.Position = 0;
        Assert.True(SessionFile.LooksLikeSessionFile(file.ToArray()));

        var loaded = await SessionFile.ReadAsync(new MemoryStream(file.ToArray()), CancellationToken.None);
        Assert.Equal("Wi-Fi", loaded.Info.SourceName);
        Assert.Equal("tcp port 80", loaded.Info.CaptureFilter);
        Assert.Equal(10, loaded.Info.PacketCount);
        Assert.Equal(100, loaded.Info.DroppedBeforeSave);
        Assert.Equal(["3", "tcp:a-b"], loaded.Info.Bookmarks.Select(b => b.Target).Order());

        var back = await ReadBack(loaded.Capture);
        Assert.Equal(raws.Count, back.Count);
        Assert.Equal("handshake", back[2].Comment);
    }

    [Fact]
    public async Task Garbage_is_not_a_session_file()
    {
        var zipWithoutInfo = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(zipWithoutInfo, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            zip.CreateEntry("hello.txt");
        }

        var error = await Assert.ThrowsAsync<CaptureFileException>(() => SessionFile.ReadAsync(new MemoryStream(zipWithoutInfo.ToArray()), CancellationToken.None));
        Assert.Equal(SessionFile.Invalid, error.Code);
        Assert.False(SessionFile.LooksLikeSessionFile([0xD4, 0xC3, 0xB2, 0xA1]));
    }

    [Fact]
    public void App_capture_filter_lists_the_apps_ports()
    {
        var app = new AppSockets("chrome", [10, 11], [50000, 50001], [5353]);
        Assert.Equal("(tcp and (port 50000 or port 50001)) or (udp and (port 5353))", CaptureFilters.ForApplication(app));
        Assert.Null(CaptureFilters.ForApplication(new AppSockets("idle", [1], [], [])));
        Assert.Contains(CaptureFilters.Presets, p => p.Id == "dns" && p.Expression == "port 53");
    }

    [Fact]
    public void Empty_capture_filter_is_valid_and_checks_never_throw()
    {
        Assert.True(CaptureFilters.Check("  ").Valid);
        // Without libpcap the answer is "unknown" (null); with it, this is a syntax error.
        var result = CaptureFilters.Check("tcp port port");
        Assert.NotEqual(true, result.Valid);
    }

    private static byte[] Table(int rowSize, params byte[][] rows)
    {
        var table = new byte[4 + rowSize * rows.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(table, (uint)rows.Length);
        for (var i = 0; i < rows.Length; i++) rows[i].CopyTo(table, 4 + i * rowSize);
        return table;
    }

    private static byte[] Port(int port) => [(byte)(port >> 8), (byte)port, 0, 0];
    private static byte[] U32(int value) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)value); return b; }

    [Fact]
    public void Socket_tables_parse_ipv4_and_ipv6_rows()
    {
        var tcp4 = Table(SocketTable.Tcp4RowSize,
            [.. U32(5), 192, 168, 1, 20, .. Port(50000), 93, 184, 216, 34, .. Port(443), .. U32(1234)]);
        var row = Assert.Single(SocketTable.ParseTcp4(tcp4));
        Assert.Equal(new SocketOwner(ProtocolIds.Tcp, IPAddress.Parse("192.168.1.20"), 50000, 1234), row);

        var v6 = IPAddress.Parse("2001:db8::20").GetAddressBytes();
        var udp6 = Table(SocketTable.Udp6RowSize, [.. v6, .. U32(0), .. Port(5353), .. U32(42)]);
        Assert.Equal(new SocketOwner(ProtocolIds.Udp, IPAddress.Parse("2001:db8::20"), 5353, 42), Assert.Single(SocketTable.ParseUdp6(udp6)));

        var tcp6 = Table(SocketTable.Tcp6RowSize, [.. v6, .. U32(0), .. Port(443), .. new byte[16], .. U32(0), .. Port(0), .. U32(2), .. U32(9)]);
        Assert.Equal(9, Assert.Single(SocketTable.ParseTcp6(tcp6)).ProcessId);

        var udp4 = Table(SocketTable.Udp4RowSize, [0, 0, 0, 0, .. Port(53), .. U32(4)]);
        Assert.Equal(IPAddress.Any, Assert.Single(SocketTable.ParseUdp4(udp4)).LocalAddress);

        Assert.Empty(SocketTable.ParseTcp4([1, 0]));                 // too short
        Assert.Empty(SocketTable.ParseTcp4([5, 0, 0, 0, 1, 2, 3])); // count larger than the data
    }

    [Fact]
    public void Process_map_matches_exact_and_wildcard_sockets()
    {
        var rows = new List<SocketOwner>
        {
            new(ProtocolIds.Tcp, IPAddress.Parse("192.168.1.20"), 50000, 100),
            new(ProtocolIds.Udp, IPAddress.Any, 5353, 200),
            new(ProtocolIds.Udp, IPAddress.Parse("192.168.1.20"), 5353, 300),
        };
        using var map = new ProcessMap(() => rows, pid => ($"app{pid}", $"C:\\\\app{pid}.exe"), autoRefresh: false);

        Assert.Equal(new ProcessRef(100, "app100"), map.Resolve(ProtocolIds.Tcp, new IPEndPoint(IPAddress.Parse("192.168.1.20"), 50000)));
        Assert.Equal(300, map.Resolve(ProtocolIds.Udp, new IPEndPoint(IPAddress.Parse("192.168.1.20"), 5353))!.ProcessId);
        Assert.Equal(200, map.Resolve(ProtocolIds.Udp, new IPEndPoint(IPAddress.Parse("10.0.0.5"), 5353))!.ProcessId);
        Assert.Null(map.Resolve(ProtocolIds.Tcp, new IPEndPoint(IPAddress.Parse("192.168.1.20"), 1)));
        Assert.Equal("C:\\\\app100.exe", map.PathOf(100));

        var apps = map.Applications();
        Assert.Equal(["app100", "app200", "app300"], apps.Select(a => a.Name));
        Assert.Equal([50000], apps[0].TcpPorts);
    }
}
