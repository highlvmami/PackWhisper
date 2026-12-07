using PackWhisper.Core.Branding;
using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

public enum ExportFormat { Pcap, PcapNg }

/// <summary>A packet to export, with an optional comment (a G4 note, written as a pcapng packet comment: P11).</summary>
public readonly record struct ExportItem(RawPacket Packet, string? Comment = null);

/// <summary>
/// Saves packets to a capture file Wireshark can open (A3).
///
/// Privacy (section 2): this is the one place where full packet contents leave memory,
/// and only because the user explicitly asked for it after seeing the warning in the UI.
/// </summary>
public static class CaptureExporter
{
    public const string MixedLinkTypes = "errors.export.mixedLinkTypes";

    /// <summary>Classic pcap stores one link type for the whole file.</summary>
    public static bool CanWritePcap(IEnumerable<RawPacket> packets) =>
        packets.Select(p => p.LinkType).Distinct().Take(2).Count() <= 1;

    /// <returns>Number of packets written.</returns>
    /// <exception cref="CaptureFileException">pcap was requested for packets with different link types.</exception>
    public static int Write(Stream stream, IReadOnlyCollection<ExportItem> items, ExportFormat format, string? comment = null)
    {
        if (format == ExportFormat.Pcap)
        {
            // Classic pcap has no place for comments; notes are only kept in pcapng.
            if (!CanWritePcap(items.Select(i => i.Packet)))
            {
                throw new CaptureFileException(MixedLinkTypes, "Packets have different link types; classic pcap can hold only one.");
            }

            var linkType = items.Count > 0 ? items.First().Packet.LinkType : LinkType.Ethernet;
            using var pcap = new PcapWriter(stream, linkType);
            foreach (var i in items) pcap.Write(i.Packet);
            return items.Count;
        }

        using var ng = new PcapNgWriter(stream, $"{AppInfo.ProductName} {AppInfo.Version.ToString(3)}", comment);
        foreach (var i in items) ng.Write(i.Packet, i.Comment);
        return items.Count;
    }
}
