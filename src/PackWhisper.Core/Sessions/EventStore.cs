using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Sessions;

/// <summary>
/// In-memory list of a session's <see cref="NetEvent"/>s. Never written to disk or logs:
/// events can contain DNS names, SNI and HTTP headers (H3).
///
/// Follows the packet ring buffer (A6): when old packets are dropped, the events that only
/// point at those packets go too (<see cref="EvictBefore"/>). A hard cap protects against
/// sessions that produce far more events than packets. Positions given to
/// <see cref="Query"/> are absolute (they keep counting after eviction).
/// </summary>
public sealed class EventStore
{
    public const int DefaultCapacity = 1_000_000;
    private readonly List<NetEvent> _events = new();
    private readonly object _gate = new();
    private readonly int _capacity;
    private int _head;
    private long _evicted;

    public EventStore(int capacity = DefaultCapacity) => _capacity = capacity;

    /// <summary>Events removed from the front (ring buffer or cap).</summary>
    public long Evicted
    {
        get
        {
            lock (_gate) return _evicted;
        }
    }

    public int Count
    {
        get
        {
            lock (_gate) return _events.Count - _head;
        }
    }

    public void AddRange(IEnumerable<NetEvent> events)
    {
        lock (_gate)
        {
            foreach (var e in events)
            {
                _events.Add(e);
                if (_events.Count - _head > _capacity) RemoveFirst();
            }

            Compact();
        }
    }

    /// <summary>Drops events whose packets are all older than <paramref name="firstPacketNumber"/>.</summary>
    public void EvictBefore(long firstPacketNumber)
    {
        lock (_gate)
        {
            while (_head < _events.Count)
            {
                var numbers = _events[_head].PacketNumbers;
                var newest = numbers.Count == 0 ? long.MaxValue : numbers[^1];
                if (newest >= firstPacketNumber) break;
                RemoveFirst();
            }

            Compact();
        }
    }

    private void RemoveFirst()
    {
        _events[_head] = null!;
        _head++;
        _evicted++;
    }

    private void Compact()
    {
        if (_head > 4096 && _head > (_events.Count >> 1))
        {
            _events.RemoveRange(0, _head);
            _head = 0;
        }
    }

    /// <summary>Events from absolute position <paramref name="from"/> (0 = first event ever), optionally filtered.</summary>
    public IReadOnlyList<NetEvent> Query(long from, int count, Func<NetEvent, bool>? filter = null)
    {
        lock (_gate)
        {
            var start = _head + (int)Math.Max(0, Math.Min(int.MaxValue, from - _evicted));
            var take = Math.Clamp(count, 0, 10_000);
            var result = new List<NetEvent>(Math.Min(take, 256));
            for (var i = start; i < _events.Count && result.Count < take; i++)
            {
                if (filter is null || filter(_events[i])) result.Add(_events[i]);
            }

            return result;
        }
    }

    /// <summary>All events currently held, oldest first.</summary>
    public IReadOnlyList<NetEvent> Snapshot()
    {
        lock (_gate) return _events.GetRange(_head, _events.Count - _head);
    }
}
