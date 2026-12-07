namespace PackWhisper.Capture.Files;

public enum CaptureFileFormat { Unknown, Pcap, PcapNg }

public static class CaptureFileFormatDetector
{
    /// <summary>Recognises a capture file by its first 4 bytes ("magic number").</summary>
    public static CaptureFileFormat Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length < 4) return CaptureFileFormat.Unknown;
        uint magic = (uint)(header[0] << 24 | header[1] << 16 | header[2] << 8 | header[3]);
        return magic switch
        {
            0xA1B2C3D4 or 0xD4C3B2A1 or 0xA1B23C4D or 0x4D3CB2A1 => CaptureFileFormat.Pcap,
            0x0A0D0D0A => CaptureFileFormat.PcapNg,
            _ => CaptureFileFormat.Unknown,
        };
    }
}
