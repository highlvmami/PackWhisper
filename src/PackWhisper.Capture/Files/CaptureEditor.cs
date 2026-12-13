using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

/// <summary>Merge, split, shift and trim captures (like mergecap and editcap). Pure functions over packet lists.</summary>
public static class CaptureEditor
{
    /// <summary>Merges lists into one, ordered by time. The sort is stable, so equal times keep their input order.</summary>
    public static List<RawPacket> Merge(IEnumerable<IReadOnlyList<RawPacket>> inputs, bool chronological = true)
    {
        var all = inputs.SelectMany(i => i).ToList();
        return chronological ? all.Select((p, i) => (p, i)).OrderBy(x => x.p.Timestamp).ThenBy(x => x.i).Select(x => x.p).ToList() : all;
    }

    /// <summary>Appends the packets of each list one after another, in the order given.</summary>
    public static List<RawPacket> Concatenate(IEnumerable<IReadOnlyList<RawPacket>> inputs) => Merge(inputs, chronological: false);

    public static List<RawPacket> Shift(IEnumerable<RawPacket> packets, TimeSpan by) =>
        packets.Select(p => p with { Timestamp = p.Timestamp + by }).ToList();

    public static List<RawPacket> Trim(IEnumerable<RawPacket> packets, DateTimeOffset? from, DateTimeOffset? to) =>
        packets.Where(p => (from is null || p.Timestamp >= from) && (to is null || p.Timestamp < to)).ToList();

    public static List<List<RawPacket>> SplitByCount(IReadOnlyList<RawPacket> packets, int perFile)
    {
        if (perFile < 1) throw new ArgumentOutOfRangeException(nameof(perFile));
        var parts = new List<List<RawPacket>>();
        for (var i = 0; i < packets.Count; i += perFile) parts.Add(packets.Skip(i).Take(perFile).ToList());
        return parts;
    }

    /// <summary>Starts a new part whenever a packet is at least <paramref name="seconds"/> after the first packet of the current part.</summary>
    public static List<List<RawPacket>> SplitByDuration(IReadOnlyList<RawPacket> packets, double seconds)
    {
        if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        var parts = new List<List<RawPacket>>();
        List<RawPacket>? current = null;
        DateTimeOffset start = default;
        foreach (var p in packets)
        {
            if (current is null || (p.Timestamp - start).TotalSeconds >= seconds)
            {
                current = new List<RawPacket>();
                parts.Add(current);
                start = p.Timestamp;
            }
            current.Add(p);
        }
        return parts;
    }

    /// <summary>Writes pcap when the name ends with .pcap and every packet fits it, otherwise pcapng.</summary>
    public static ExportFormat FormatFor(string path, IEnumerable<RawPacket> packets) =>
        path.EndsWith(".pcap", StringComparison.OrdinalIgnoreCase) && CaptureExporter.CanWritePcap(packets) ? ExportFormat.Pcap : ExportFormat.PcapNg;
}
