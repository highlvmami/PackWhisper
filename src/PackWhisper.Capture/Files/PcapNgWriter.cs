using System.Buffers.Binary;
using System.Text;
using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

/// <summary>
/// Writes pcapng files (little-endian, microsecond timestamps) that Wireshark opens (A3).
/// Unlike classic pcap, pcapng can hold packets of several interfaces / link types in one
/// file: every distinct (link type, interface) pair gets its own Interface Description Block
/// and each Enhanced Packet Block points at it by index.
/// </summary>
public sealed class PcapNgWriter : IDisposable
{
    private const uint SectionHeaderType = 0x0A0D0D0A;
    private const uint InterfaceDescriptionType = 0x00000001;
    private const uint EnhancedPacketType = 0x00000006;
    private const ushort OptEndOfOpt = 0;
    private const ushort OptComment = 1;
    private const ushort OptShbUserAppl = 4;
    private const ushort OptIfName = 2;

    private readonly Stream _stream;
    private readonly bool _ownsStream;
    private readonly int _snapLength;
    private readonly Dictionary<(LinkType, string?), uint> _interfaces = new();

    /// <param name="application">Written as shb_userappl, e.g. "PackWhisper 0.5.0".</param>
    /// <param name="comment">Optional section comment.</param>
    public PcapNgWriter(Stream stream, string application, string? comment = null, int snapLength = 262144, bool ownsStream = false)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        _snapLength = snapLength;

        var options = new List<(ushort, byte[])> { (OptShbUserAppl, Encoding.UTF8.GetBytes(application)) };
        if (!string.IsNullOrEmpty(comment)) options.Add((OptComment, Encoding.UTF8.GetBytes(comment)));

        var fixedPart = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(fixedPart, 0x1A2B3C4D);   // byte-order magic
        BinaryPrimitives.WriteUInt16LittleEndian(fixedPart.AsSpan(4), 1);  // major
        BinaryPrimitives.WriteUInt16LittleEndian(fixedPart.AsSpan(6), 0);  // minor
        BinaryPrimitives.WriteInt64LittleEndian(fixedPart.AsSpan(8), -1);  // section length unknown
        WriteBlock(SectionHeaderType, fixedPart, options);
    }

    public int InterfaceCount => _interfaces.Count;

    /// <param name="comment">Packet comment (opt_comment); Wireshark shows it in the packet details (P11).</param>
    public void Write(RawPacket packet, string? comment = null)
    {
        var index = InterfaceIndex(packet.LinkType, packet.InterfaceId);
        var unixMicros = (ulong)((packet.Timestamp.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10);
        var data = packet.Data;
        var body = new byte[20 + Pad4(data.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(body, index);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), (uint)(unixMicros >> 32));
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), (uint)unixMicros);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(12), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(16), (uint)Math.Max(packet.OriginalLength, data.Length));
        data.CopyTo(body.AsSpan(20));
        var options = string.IsNullOrEmpty(comment) ? null : new List<(ushort, byte[])> { (OptComment, Encoding.UTF8.GetBytes(comment)) };
        WriteBlock(EnhancedPacketType, body, options);
    }

    private uint InterfaceIndex(LinkType linkType, string? interfaceId)
    {
        if (_interfaces.TryGetValue((linkType, interfaceId), out var index)) return index;
        index = (uint)_interfaces.Count;
        _interfaces[(linkType, interfaceId)] = index;

        var fixedPart = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(fixedPart, (ushort)linkType);
        BinaryPrimitives.WriteUInt32LittleEndian(fixedPart.AsSpan(4), (uint)_snapLength);
        // if_tsresol is omitted: the default (10^-6, microseconds) is what we write.
        var options = string.IsNullOrEmpty(interfaceId) ? null : new List<(ushort, byte[])> { (OptIfName, Encoding.UTF8.GetBytes(interfaceId)) };
        WriteBlock(InterfaceDescriptionType, fixedPart, options);
        return index;
    }

    /// <summary>Block = type, total length, body, options (each padded to 32 bits), total length again.</summary>
    private void WriteBlock(uint type, byte[] body, List<(ushort Code, byte[] Value)>? options)
    {
        var optionsLength = 0;
        if (options is { Count: > 0 })
        {
            optionsLength = options.Sum(o => 4 + Pad4(o.Value.Length)) + 4; // + opt_endofopt
        }

        var total = 12 + body.Length + optionsLength;
        var block = new byte[total];
        BinaryPrimitives.WriteUInt32LittleEndian(block, type);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), (uint)total);
        body.CopyTo(block.AsSpan(8));
        var at = 8 + body.Length;
        if (options is { Count: > 0 })
        {
            foreach (var (code, value) in options)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at), code);
                BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at + 2), (ushort)Math.Min(value.Length, ushort.MaxValue));
                value.CopyTo(block.AsSpan(at + 4));
                at += 4 + Pad4(value.Length);
            }

            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at), OptEndOfOpt);
            at += 4;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(at), (uint)total);
        _stream.Write(block);
    }

    private static int Pad4(int length) => (length + 3) & ~3;

    public void Dispose()
    {
        _stream.Flush();
        if (_ownsStream) _stream.Dispose();
    }
}
