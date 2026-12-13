using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

/// <summary>
/// Long captures: packets go to numbered files (name-001.pcapng, name-002.pcapng ...) and only the newest
/// <paramref name="keepFiles"/> files stay on disk. A new file starts after a number of packets or seconds.
/// </summary>
public sealed class RingFileWriter(string stem, string extension, int keepFiles, int packetsPerFile, double secondsPerFile, string? comment = null)
{
    private readonly List<ExportItem> _segment = [];
    private readonly Queue<string> _written = new();
    private DateTimeOffset? _start;
    private int _index;

    public long TotalPackets { get; private set; }
    public IReadOnlyCollection<string> Files => _written;

    public void Add(RawPacket packet)
    {
        // A packet that comes too late for the current file opens the next one.
        if (_start is { } start && (packet.Timestamp - start).TotalSeconds >= secondsPerFile) Flush();
        _start ??= packet.Timestamp;
        _segment.Add(new ExportItem(packet));
        TotalPackets++;
        if (_segment.Count >= packetsPerFile) Flush();
    }

    public void Flush()
    {
        if (_segment.Count == 0) return;
        var path = $"{stem}-{++_index:D3}{(extension.Length > 0 ? extension : ".pcapng")}";
        using (var file = File.Create(path)) CaptureExporter.Write(file, _segment.ToArray(), ExportFormat.PcapNg, comment);
        _written.Enqueue(path);
        while (keepFiles > 0 && _written.Count > keepFiles) File.Delete(_written.Dequeue());
        _segment.Clear();
        _start = null;
    }
}
