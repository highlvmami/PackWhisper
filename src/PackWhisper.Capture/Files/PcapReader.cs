using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

/// <summary>
/// Classic libpcap format (wiki.wireshark.org/Development/LibpcapFileFormat):
/// a 24-byte global header followed by records of (16-byte header + packet bytes).
/// The magic number tells byte order and whether timestamps are micro- or nanoseconds.
/// </summary>
internal sealed class PcapReader : ICaptureFileReader
{
    private const int MaxRecordLength = 256 * 1024 * 1024;
    private readonly Stream _stream;
    private readonly byte[] _recordHeader = new byte[16];
    private EndianReader _endian;
    private ulong _unitsPerSecond;
    private LinkType _linkType;
    private bool _headerRead;

    public PcapReader(Stream stream) => _stream = stream;

    public bool Truncated { get; private set; }

    public async ValueTask<RawPacket?> ReadNextAsync(CancellationToken cancellationToken)
    {
        if (!_headerRead)
        {
            await ReadGlobalHeaderAsync(cancellationToken).ConfigureAwait(false);
        }

        var read = await _stream.ReadFullyAsync(_recordHeader, cancellationToken).ConfigureAwait(false);
        if (read == 0) return null;
        if (read < _recordHeader.Length) { Truncated = true; return null; }

        var (seconds, fraction, capturedLength, originalLength) = ParseRecordHeader();
        if (capturedLength > MaxRecordLength)
        {
            throw new CaptureFileException(CaptureFileException.Corrupt, $"Record length {capturedLength} is not plausible.");
        }

        var data = new byte[capturedLength];
        if (await _stream.ReadFullyAsync(data, cancellationToken).ConfigureAwait(false) < data.Length)
        {
            Truncated = true;
            return null;
        }

        var timestamp = StreamExtensions.FromUnixUnits(seconds * _unitsPerSecond + fraction, _unitsPerSecond);
        return new RawPacket(timestamp, _linkType, data, (int)Math.Min(originalLength, int.MaxValue));
    }

    private (uint Seconds, uint Fraction, uint Captured, uint Original) ParseRecordHeader()
    {
        var h = _recordHeader.AsSpan();
        return (_endian.U32(h), _endian.U32(h[4..]), _endian.U32(h[8..]), _endian.U32(h[12..]));
    }

    private async ValueTask ReadGlobalHeaderAsync(CancellationToken ct)
    {
        var header = new byte[24];
        if (await _stream.ReadFullyAsync(header, ct).ConfigureAwait(false) < header.Length)
        {
            throw new CaptureFileException(CaptureFileException.Corrupt, "pcap global header is incomplete.");
        }

        uint magicBe = (uint)(header[0] << 24 | header[1] << 16 | header[2] << 8 | header[3]);
        (_endian, _unitsPerSecond) = magicBe switch
        {
            0xA1B2C3D4 => (new EndianReader(true), 1_000_000UL),
            0xD4C3B2A1 => (new EndianReader(false), 1_000_000UL),
            0xA1B23C4D => (new EndianReader(true), 1_000_000_000UL),
            0x4D3CB2A1 => (new EndianReader(false), 1_000_000_000UL),
            _ => throw new CaptureFileException(CaptureFileException.UnknownFormat, "Not a pcap file."),
        };

        // Lower 16 bits: link type. Upper bits may carry FCS information (pcap 2.4+).
        _linkType = PcapLinkTypes.Normalize(_endian.U32(header.AsSpan(20)) & 0xFFFF);
        _headerRead = true;
    }
}

internal static class PcapLinkTypes
{
    /// <summary>Maps OS-specific DLT values that mean the same thing onto one <see cref="LinkType"/>.</summary>
    public static LinkType Normalize(uint linkType) => linkType switch
    {
        12 or 14 => LinkType.Raw, // DLT_RAW on some BSDs
        _ => (LinkType)linkType,
    };
}
