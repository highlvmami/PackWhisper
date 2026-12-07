using PackWhisper.Capture.Files;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.TestSupport;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Capture.Tests;

public class CaptureFileTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    private static async Task<(List<PacketInfo> Packets, FilePacketSource Source)> ReadAll(string fixture)
    {
        var source = FilePacketSource.Open(Fixtures.Path(fixture));
        var packets = new List<PacketInfo>();
        await foreach (var raw in source.ReadAsync(CancellationToken.None))
        {
            packets.Add(Pipeline.Decode(raw, packets.Count + 1));
        }

        return (packets, source);
    }

    /// <summary>Stage 1 acceptance criterion: SYN / SYN-ACK / ACK appear with the right flags.</summary>
    [Fact]
    public async Task Pcap_handshake_shows_syn_synack_ack_in_order()
    {
        var (packets, source) = await ReadAll("tcp-http-ipv4.pcap");
        await using var _ = source;

        Assert.Equal(CaptureFileFormat.Pcap, source.Format);
        Assert.Equal(10, packets.Count);
        var tcp = packets.Where(p => p.Facts.Transport == "tcp").ToList();
        Assert.Equal(TcpFlags.Syn, tcp[0].Facts.TcpFlags);
        Assert.Equal(TcpFlags.Syn | TcpFlags.Ack, tcp[1].Facts.TcpFlags);
        Assert.Equal(TcpFlags.Ack, tcp[2].Facts.TcpFlags);
        // The server acknowledges the client's ISN + 1, and the client the server's.
        Assert.Equal(tcp[0].Facts.TcpSequenceNumber + 1, tcp[1].Facts.TcpAcknowledgmentNumber);
        Assert.Equal(tcp[1].Facts.TcpSequenceNumber + 1, tcp[2].Facts.TcpAcknowledgmentNumber);
        Assert.Equal(1460, tcp[0].Facts.TcpMss);
        Assert.Equal("192.0.2.10", tcp[0].Source);
        Assert.Equal("198.51.100.20", tcp[0].Destination);
        Assert.Equal(TcpFlags.Fin | TcpFlags.Ack, tcp[6].Facts.TcpFlags);
    }

    [Fact]
    public async Task Pcap_timestamps_have_microsecond_precision()
    {
        var (packets, source) = await ReadAll("tcp-http-ipv4.pcap");
        await using var _ = source;

        Assert.Equal(DateTimeOffset.Parse("2026-01-01T00:00:00Z"), packets[0].Timestamp);
        Assert.Equal(TimeSpan.FromMicroseconds(12_500), packets[1].Timestamp - packets[0].Timestamp);
    }

    [Fact]
    public async Task Pcapng_ipv6_handshake_with_nanosecond_resolution()
    {
        var (packets, source) = await ReadAll("tcp-handshake-ipv6.pcapng");
        await using var _ = source;

        Assert.Equal(CaptureFileFormat.PcapNg, source.Format);
        Assert.Equal(4, packets.Count); // the statistics block is skipped
        Assert.Equal(TcpFlags.Syn, packets[0].Facts.TcpFlags);
        Assert.Equal(TcpFlags.Syn | TcpFlags.Ack, packets[1].Facts.TcpFlags);
        Assert.Equal(TcpFlags.Ack, packets[2].Facts.TcpFlags);
        Assert.Equal("2001:db8::10", packets[0].Source);
        Assert.Equal("fixture0", packets[0].Raw.InterfaceId);
        Assert.Equal(TimeSpan.FromTicks(32_500), packets[1].Timestamp - packets[0].Timestamp); // 3.25 ms
        Assert.Equal(["eth", "ipv6", "udp", "data"], packets[3].Layers.Select(l => l.ProtocolId));
    }

    [Fact]
    public async Task Loopback_capture_uses_the_null_link_type()
    {
        var (packets, source) = await ReadAll("loopback-null.pcap");
        await using var _ = source;

        Assert.Equal(LinkType.Null, packets[0].Raw.LinkType);
        Assert.Equal(TcpFlags.Syn, packets[0].Facts.TcpFlags);
    }

    [Fact]
    public async Task Truncated_file_returns_complete_packets_and_flags_it()
    {
        var (packets, source) = await ReadAll("truncated.pcap");
        await using var _ = source;

        Assert.Equal(9, packets.Count);
        Assert.True(source.Truncated);
    }

    [Fact]
    public async Task Non_capture_file_is_rejected_with_a_translatable_code()
    {
        await using var source = FilePacketSource.Open(Fixtures.Path("not-a-capture.txt"));
        var ex = await Assert.ThrowsAsync<CaptureFileException>(async () =>
        {
            await foreach (var _ in source.ReadAsync(CancellationToken.None)) { }
        });
        Assert.Equal(CaptureFileException.UnknownFormat, ex.Code);
    }

    [Fact]
    public async Task Progress_reaches_the_file_size()
    {
        var (_, source) = await ReadAll("tcp-http-ipv4.pcap");
        await using var __ = source;

        Assert.Equal(1.0, source.Progress!.Value.Fraction);
    }

    [Fact]
    public async Task Writer_output_reads_back_identically()
    {
        var originals = new[]
        {
            Raw(Ethernet(0x0800, Ipv4("192.0.2.1", "192.0.2.2", 6, Tcp(1, 2, 3, 4, Syn)))),
            Raw(Ethernet(0x86DD, Ipv6("2001:db8::1", "2001:db8::2", 17, Udp(5, 6, [9]))), secondsOffset: 2),
        };
        var stream = new MemoryStream();
        using (var writer = new PcapWriter(stream, LinkType.Ethernet))
        {
            foreach (var p in originals) writer.Write(p);
        }

        stream.Position = 0;
        await using var source = new FilePacketSource(stream, "memory.pcap");
        var read = new List<RawPacket>();
        await foreach (var p in source.ReadAsync(CancellationToken.None)) read.Add(p);

        Assert.Equal(originals.Length, read.Count);
        for (var i = 0; i < read.Count; i++)
        {
            Assert.Equal(originals[i].Data, read[i].Data);
            Assert.Equal(originals[i].Timestamp, read[i].Timestamp);
            Assert.Equal(LinkType.Ethernet, read[i].LinkType);
        }
    }

    [Fact]
    public void Format_detection_by_magic_number()
    {
        Assert.Equal(CaptureFileFormat.Pcap, CaptureFileFormatDetector.Detect([0xD4, 0xC3, 0xB2, 0xA1]));
        Assert.Equal(CaptureFileFormat.Pcap, CaptureFileFormatDetector.Detect([0xA1, 0xB2, 0x3C, 0x4D]));
        Assert.Equal(CaptureFileFormat.PcapNg, CaptureFileFormatDetector.Detect([0x0A, 0x0D, 0x0D, 0x0A]));
        Assert.Equal(CaptureFileFormat.Unknown, CaptureFileFormatDetector.Detect([0x50, 0x4B, 0x03, 0x04]));
        Assert.Equal(CaptureFileFormat.Unknown, CaptureFileFormatDetector.Detect([0xA1]));
    }
}
