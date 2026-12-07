using PackWhisper.Core.Packets;

namespace PackWhisper.Core.Sessions;

/// <summary>
/// In-memory packet list of one session (H3: never written to disk).
/// Thread-safe: the capture loop appends while the API reads pages.
/// The memory-bounded ring buffer (A6) replaces the plain list in stage 5.
/// </summary>
public sealed class PacketStore
{
    private readonly List<PacketInfo> _packets = new();
    private readonly ReaderWriterLockSlim _lock = new();
    private long _capturedBytes;

    public int Count
    {
        get
        {
            _lock.EnterReadLock();
            try { return _packets.Count; }
            finally { _lock.ExitReadLock(); }
        }
    }

    public long CapturedBytes => Interlocked.Read(ref _capturedBytes);

    public void Add(PacketInfo packet)
    {
        _lock.EnterWriteLock();
        try { _packets.Add(packet); }
        finally { _lock.ExitWriteLock(); }

        Interlocked.Add(ref _capturedBytes, packet.Raw.CapturedLength);
    }

    /// <summary>Returns packets with <c>Number</c> in [<paramref name="fromNumber"/>, +<paramref name="count"/>).</summary>
    public IReadOnlyList<PacketInfo> GetRange(long fromNumber, int count)
    {
        _lock.EnterReadLock();
        try
        {
            if (_packets.Count == 0) return Array.Empty<PacketInfo>();
            // Numbers are contiguous and start at the first packet's number.
            var first = _packets[0].Number;
            var start = (int)Math.Max(0, fromNumber - first);
            if (start >= _packets.Count) return Array.Empty<PacketInfo>();
            var take = Math.Min(count, _packets.Count - start);
            return _packets.GetRange(start, take);
        }
        finally { _lock.ExitReadLock(); }
    }

    public PacketInfo? Get(long number)
    {
        var range = GetRange(number, 1);
        return range.Count == 1 ? range[0] : null;
    }
}
