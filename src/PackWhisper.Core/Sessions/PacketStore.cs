using PackWhisper.Core.Packets;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Sessions;

/// <summary>Memory limits of the packet ring buffer (A6). Zero means "no limit" for that dimension.</summary>
/// <param name="MaxBytes">Estimated memory the stored packets may use.</param>
/// <param name="MaxPackets">Packets kept at most.</param>
public sealed record RingBufferLimits(long MaxBytes, int MaxPackets)
{
    public static RingBufferLimits Unlimited { get; } = new(0, 0);

    /// <summary>500 MB, the default from the spec.</summary>
    public static RingBufferLimits Default { get; } = new(500L * 1024 * 1024, 0);

    public static RingBufferLimits FromMegabytes(int megabytes, int maxPackets = 0) =>
        new(megabytes <= 0 ? 0 : megabytes * 1024L * 1024L, Math.Max(0, maxPackets));
}

/// <summary>
/// In-memory packet list of one session (H3: never written to disk), bounded as a ring
/// buffer (A6): once the memory or packet limit is reached the oldest packets are dropped,
/// so a capture can run for hours without the app growing forever. Packet numbers keep
/// counting; a dropped number simply returns nothing.
///
/// Thread-safe: the capture loop appends while the API reads pages.
/// </summary>
public sealed class PacketStore
{
    private readonly List<PacketInfo> _packets = new();
    private readonly ReaderWriterLockSlim _lock = new();
    private RingBufferLimits _limits;
    private int _head;          // index of the oldest live packet in _packets
    private long _capturedBytes;
    private long _memoryBytes;
    private long _evicted;
    private long _evictedBytes;

    public PacketStore(RingBufferLimits? limits = null) => _limits = limits ?? RingBufferLimits.Unlimited;

    public RingBufferLimits Limits => _limits;

    /// <summary>Packets currently held.</summary>
    public int Count
    {
        get
        {
            _lock.EnterReadLock();
            try { return _packets.Count - _head; }
            finally { _lock.ExitReadLock(); }
        }
    }

    /// <summary>Captured bytes of every packet ever added, including evicted ones.</summary>
    public long CapturedBytes => Interlocked.Read(ref _capturedBytes);

    /// <summary>Estimated memory of the packets currently held.</summary>
    public long MemoryBytes => Interlocked.Read(ref _memoryBytes);

    /// <summary>Packets dropped from the front because the buffer was full.</summary>
    public long Evicted => Interlocked.Read(ref _evicted);

    public long EvictedBytes => Interlocked.Read(ref _evictedBytes);

    /// <summary>Number of the oldest packet still held, null when empty.</summary>
    public long? FirstNumber
    {
        get
        {
            _lock.EnterReadLock();
            try { return _packets.Count > _head ? _packets[_head].Number : null; }
            finally { _lock.ExitReadLock(); }
        }
    }

    /// <summary>Changes the limits (settings changed); trims immediately if needed.</summary>
    public void SetLimits(RingBufferLimits limits)
    {
        _lock.EnterWriteLock();
        try
        {
            _limits = limits;
            TrimLocked();
        }
        finally { _lock.ExitWriteLock(); }
    }

    /// <summary>Decodes a packet again with its full field tree; set by the session that owns the store.</summary>
    public Func<PacketInfo, IReadOnlyList<ProtocolLayer>>? Redecode { get; set; }

    /// <summary>The layers with their fields: re-decoded when the stored packet dropped them to save memory.</summary>
    public IReadOnlyList<ProtocolLayer> LayersOf(PacketInfo packet) =>
        packet.FieldsDropped && Redecode is { } redecode ? redecode(packet) : packet.Layers;

    public void Add(PacketInfo packet)
    {
        packet.DropFields();
        var size = EstimateMemory(packet);
        _lock.EnterWriteLock();
        try
        {
            _packets.Add(packet);
            _memoryBytes += size;
            TrimLocked();
        }
        finally { _lock.ExitWriteLock(); }

        Interlocked.Add(ref _capturedBytes, packet.Raw.CapturedLength);
    }

    private void TrimLocked()
    {
        // Always keep the newest packet, even if it alone is over the limit.
        while (_packets.Count - _head > 1 && OverLimit())
        {
            var old = _packets[_head];
            _packets[_head] = null!; // let the GC take it now
            _head++;
            var size = EstimateMemory(old);
            _memoryBytes -= size;
            _evicted++;
            _evictedBytes += old.Raw.CapturedLength;
        }

        // Compact once the dead prefix is large, so the list does not grow without bound.
        if (_head > 4096 && _head > (_packets.Count >> 1))
        {
            _packets.RemoveRange(0, _head);
            _head = 0;
        }
    }

    private bool OverLimit() =>
        (_limits.MaxBytes > 0 && _memoryBytes > _limits.MaxBytes)
        || (_limits.MaxPackets > 0 && _packets.Count - _head > _limits.MaxPackets);

    /// <summary>Returns packets with <c>Number</c> in [<paramref name="fromNumber"/>, +<paramref name="count"/>), skipping evicted ones.</summary>
    public IReadOnlyList<PacketInfo> GetRange(long fromNumber, int count)
    {
        _lock.EnterReadLock();
        try
        {
            var live = _packets.Count - _head;
            if (live == 0 || count <= 0) return Array.Empty<PacketInfo>();
            // Numbers are contiguous from the oldest live packet.
            var first = _packets[_head].Number;
            var start = (int)Math.Max(0, fromNumber - first);
            if (start >= live) return Array.Empty<PacketInfo>();
            var take = Math.Min(count, live - start);
            return _packets.GetRange(_head + start, take);
        }
        finally { _lock.ExitReadLock(); }
    }

    public PacketInfo? Get(long number)
    {
        var range = GetRange(number, 1);
        return range.Count == 1 && range[0].Number == number ? range[0] : null;
    }

    /// <summary>Copy of all packets currently held, oldest first (export, A3).</summary>
    public IReadOnlyList<PacketInfo> Snapshot()
    {
        _lock.EnterReadLock();
        try { return _packets.GetRange(_head, _packets.Count - _head); }
        finally { _lock.ExitReadLock(); }
    }

    /// <summary>
    /// Rough memory cost of one decoded packet: the raw bytes plus the decoded layer tree
    /// (records, strings, lists). Deliberately generous so the real usage stays below the limit.
    /// </summary>
    public static long EstimateMemory(PacketInfo packet)
    {
        const int packetOverhead = 700;   // PacketInfo, RawPacket, PacketFacts, PacketAnalysis and the event it produced (measured, see docs/PERFORMANCE.md)
        const int layerOverhead = 120;
        const int fieldOverhead = 112;    // record + key/value strings
        long size = packetOverhead + packet.Raw.Data.Length + 24;
        foreach (var layer in packet.Layers)
        {
            size += layerOverhead + (layer.Summary.Length * 2);
            size += CountFields(layer.Fields) * fieldOverhead;
        }

        return size;
    }

    private static int CountFields(IReadOnlyList<ProtocolField> fields)
    {
        var n = fields.Count;
        foreach (var f in fields)
        {
            if (f.Children is { Count: > 0 } children) n += CountFields(children);
        }

        return n;
    }
}
