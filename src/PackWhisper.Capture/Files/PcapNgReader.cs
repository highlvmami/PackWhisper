using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

/// <summary>
/// pcapng format (IETF draft-ietf-opsawg-pcapng). The file is a sequence of blocks:
/// Section Header (byte order), Interface Description (link type, timestamp
/// resolution per interface), Enhanced/Simple Packet blocks (the packets) and others
/// we skip (statistics, name resolution, comments). A file may contain several sections.
/// </summary>
internal sealed class PcapNgReader : ICaptureFileReader
{
    private const uint SectionHeaderType = 0x0A0D0D0A;
    private const uint InterfaceDescriptionType = 0x00000001;
    private const uint ObsoletePacketType = 0x00000002;
    private const uint SimplePacketType = 0x00000003;
    private const uint EnhancedPacketType = 0x00000006;
    private const int MaxBlockLength = 256 * 1024 * 1024;

    private readonly Stream _stream;
    private readonly List<InterfaceDescription> _interfaces = new();
    private readonly byte[] _blockHeader = new byte[8];
    private EndianReader _endian = new(false);

    public PcapNgReader(Stream stream) => _stream = stream;

    public bool Truncated { get; private set; }

    public async ValueTask<RawPacket?> ReadNextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var read = await _stream.ReadFullyAsync(_blockHeader, cancellationToken).ConfigureAwait(false);
            if (read == 0) return null;
            if (read < 8) { Truncated = true; return null; }

            var rawType = (uint)(_blockHeader[0] << 24 | _blockHeader[1] << 16 | _blockHeader[2] << 8 | _blockHeader[3]);
            if (rawType == SectionHeaderType)
            {
                // Byte order is only known after reading the byte-order magic that follows.
                if (!await ReadSectionHeaderAsync(cancellationToken).ConfigureAwait(false)) return null;
                continue;
            }

            var type = _endian.U32(_blockHeader);
            var totalLength = _endian.U32(_blockHeader.AsSpan(4));
            if (totalLength < 12 || totalLength > MaxBlockLength || totalLength % 4 != 0)
            {
                throw new CaptureFileException(CaptureFileException.Corrupt, $"Invalid pcapng block length {totalLength}.");
            }

            // Body + trailing copy of the length.
            var body = new byte[totalLength - 8];
            if (await _stream.ReadFullyAsync(body, cancellationToken).ConfigureAwait(false) < body.Length)
            {
                Truncated = true;
                return null;
            }

            var packet = HandleBlock(type, body);
            if (packet is not null) return packet;
        }
    }

    private RawPacket? HandleBlock(uint type, byte[] body)
    {
        var span = body.AsSpan(0, body.Length - 4);
        switch (type)
        {
            case InterfaceDescriptionType:
                _interfaces.Add(ParseInterface(span));
                return null;
            case EnhancedPacketType:
                return ParseEnhancedPacket(span);
            case SimplePacketType:
                return ParseSimplePacket(span);
            case ObsoletePacketType:
                return ParseObsoletePacket(span);
            default:
                return null; // statistics, name resolution, custom blocks ...
        }
    }

    private async ValueTask<bool> ReadSectionHeaderAsync(CancellationToken ct)
    {
        var magic = new byte[4];
        if (await _stream.ReadFullyAsync(magic, ct).ConfigureAwait(false) < 4) { Truncated = true; return false; }

        _endian = magic switch
        {
            [0x1A, 0x2B, 0x3C, 0x4D] => new EndianReader(true),
            [0x4D, 0x3C, 0x2B, 0x1A] => new EndianReader(false),
            _ => throw new CaptureFileException(CaptureFileException.Corrupt, "Bad pcapng byte-order magic."),
        };

        var totalLength = _endian.U32(_blockHeader.AsSpan(4));
        if (totalLength < 28 || totalLength > MaxBlockLength)
        {
            throw new CaptureFileException(CaptureFileException.Corrupt, "Bad pcapng section header length.");
        }

        var rest = new byte[totalLength - 12];
        if (await _stream.ReadFullyAsync(rest, ct).ConfigureAwait(false) < rest.Length) { Truncated = true; return false; }

        _interfaces.Clear(); // interface ids are per section
        return true;
    }

    private InterfaceDescription ParseInterface(ReadOnlySpan<byte> body)
    {
        var linkType = PcapLinkTypes.Normalize(_endian.U16(body));
        var unitsPerSecond = 1_000_000UL; // default resolution: microseconds
        string? name = null;

        // Options: code (2), length (2), value padded to 4 bytes. Code 0 ends the list.
        var i = 8;
        while (i + 4 <= body.Length)
        {
            var code = _endian.U16(body[i..]);
            var length = _endian.U16(body[(i + 2)..]);
            if (code == 0 || i + 4 + length > body.Length) break;
            var value = body.Slice(i + 4, length);
            if (code == 9 && length >= 1) // if_tsresol
            {
                var r = value[0];
                var exponent = r & 0x7F;
                unitsPerSecond = (r & 0x80) == 0
                    ? (ulong)Math.Pow(10, Math.Min(exponent, 19))
                    : 1UL << Math.Min(exponent, 63);
                if (unitsPerSecond == 0) unitsPerSecond = 1_000_000;
            }
            else if (code == 2) // if_name
            {
                name = System.Text.Encoding.UTF8.GetString(value).TrimEnd('\0');
            }

            i += 4 + ((length + 3) & ~3);
        }

        return new InterfaceDescription(linkType, unitsPerSecond, name);
    }

    private RawPacket ParseEnhancedPacket(ReadOnlySpan<byte> body)
    {
        if (body.Length < 20) throw new CaptureFileException(CaptureFileException.Corrupt, "Enhanced packet block too short.");
        var iface = Interface(_endian.U32(body));
        var timestamp = ((ulong)_endian.U32(body[4..]) << 32) | _endian.U32(body[8..]);
        var captured = (int)_endian.U32(body[12..]);
        var original = (int)Math.Min(_endian.U32(body[16..]), int.MaxValue);
        if (captured < 0 || 20 + captured > body.Length)
        {
            throw new CaptureFileException(CaptureFileException.Corrupt, "Enhanced packet length exceeds block.");
        }

        // Options after the padded packet data: opt_comment (1) holds a packet comment (P11).
        var comment = ReadComment(body[(20 + ((captured + 3) & ~3))..]);
        return new RawPacket(StreamExtensions.FromUnixUnits(timestamp, iface.UnitsPerSecond), iface.LinkType,
            body.Slice(20, captured).ToArray(), original, iface.Name) { Comment = comment };
    }

    private string? ReadComment(ReadOnlySpan<byte> options)
    {
        List<string>? comments = null;
        var i = 0;
        while (i + 4 <= options.Length)
        {
            var code = _endian.U16(options[i..]);
            var length = _endian.U16(options[(i + 2)..]);
            if (code == 0 || i + 4 + length > options.Length) break;
            if (code == 1 && length > 0)
            {
                (comments ??= new()).Add(System.Text.Encoding.UTF8.GetString(options.Slice(i + 4, length)).TrimEnd('\0'));
            }

            i += 4 + ((length + 3) & ~3);
        }

        return comments is null ? null : string.Join("\n", comments);
    }

    private RawPacket ParseSimplePacket(ReadOnlySpan<byte> body)
    {
        // Simple packet blocks have no timestamp and always belong to interface 0.
        var iface = Interface(0);
        var original = (int)Math.Min(_endian.U32(body), int.MaxValue);
        var captured = Math.Min(original, body.Length - 4);
        return new RawPacket(DateTimeOffset.UnixEpoch, iface.LinkType, body.Slice(4, captured).ToArray(), original, iface.Name);
    }

    private RawPacket ParseObsoletePacket(ReadOnlySpan<byte> body)
    {
        if (body.Length < 20) throw new CaptureFileException(CaptureFileException.Corrupt, "Packet block too short.");
        var iface = Interface(_endian.U16(body));
        var timestamp = ((ulong)_endian.U32(body[4..]) << 32) | _endian.U32(body[8..]);
        var captured = (int)_endian.U32(body[12..]);
        var original = (int)Math.Min(_endian.U32(body[16..]), int.MaxValue);
        if (captured < 0 || 20 + captured > body.Length)
        {
            throw new CaptureFileException(CaptureFileException.Corrupt, "Packet length exceeds block.");
        }

        return new RawPacket(StreamExtensions.FromUnixUnits(timestamp, iface.UnitsPerSecond), iface.LinkType,
            body.Slice(20, captured).ToArray(), original, iface.Name);
    }

    private InterfaceDescription Interface(uint id) =>
        id < _interfaces.Count
            ? _interfaces[(int)id]
            : throw new CaptureFileException(CaptureFileException.Corrupt, $"Packet refers to unknown interface {id}.");

    private sealed record InterfaceDescription(LinkType LinkType, ulong UnitsPerSecond, string? Name);
}
