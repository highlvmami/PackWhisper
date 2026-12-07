using System.Buffers.Binary;
using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

/// <summary>
/// Writes classic little-endian, microsecond pcap files that Wireshark opens.
/// Used by tests and fixture generation now; the user-facing export with its privacy
/// warning (A3) is built on top of it in stage 5.
/// </summary>
public sealed class PcapWriter : IDisposable
{
    private readonly Stream _stream;
    private readonly bool _ownsStream;

    public PcapWriter(Stream stream, LinkType linkType, int snapLength = 262144, bool ownsStream = false)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        Span<byte> header = stackalloc byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0xA1B2C3D4);
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], 4);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], (uint)snapLength);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)linkType);
        _stream.Write(header);
    }

    public void Write(RawPacket packet)
    {
        var unixTicks = packet.Timestamp.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        Span<byte> record = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(record, (uint)(unixTicks / TimeSpan.TicksPerSecond));
        BinaryPrimitives.WriteUInt32LittleEndian(record[4..], (uint)(unixTicks % TimeSpan.TicksPerSecond / 10));
        BinaryPrimitives.WriteUInt32LittleEndian(record[8..], (uint)packet.Data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(record[12..], (uint)Math.Max(packet.OriginalLength, packet.Data.Length));
        _stream.Write(record);
        _stream.Write(packet.Data);
    }

    public void Dispose()
    {
        _stream.Flush();
        if (_ownsStream) _stream.Dispose();
    }
}
