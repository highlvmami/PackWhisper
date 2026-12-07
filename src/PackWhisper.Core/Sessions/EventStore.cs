using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Sessions;

/// <summary>
/// In-memory list of a session's <see cref="NetEvent"/>s. Never written to disk or logs:
/// events can contain DNS names, SNI and HTTP headers (H3). Bounded; the ring buffer (A6)
/// will replace the simple cap.
/// </summary>
public sealed class EventStore
{
    public const int DefaultCapacity = 1_000_000;
    private readonly List<NetEvent> _events = new();
    private readonly object _gate = new();
    private readonly int _capacity;

    public EventStore(int capacity = DefaultCapacity) => _capacity = capacity;

    public long Dropped { get; private set; }

    public int Count
    {
        get
        {
            lock (_gate) return _events.Count;
        }
    }

    public void AddRange(IEnumerable<NetEvent> events)
    {
        lock (_gate)
        {
            foreach (var e in events)
            {
                if (_events.Count >= _capacity)
                {
                    Dropped++;
                    continue;
                }

                _events.Add(e);
            }
        }
    }

    /// <summary>Events from position <paramref name="from"/> (0-based), optionally filtered.</summary>
    public IReadOnlyList<NetEvent> Query(int from, int count, Func<NetEvent, bool>? filter = null)
    {
        lock (_gate)
        {
            IEnumerable<NetEvent> source = _events.Skip(Math.Max(0, from));
            if (filter is not null) source = source.Where(filter);
            return source.Take(Math.Clamp(count, 0, 10_000)).ToList();
        }
    }
}
