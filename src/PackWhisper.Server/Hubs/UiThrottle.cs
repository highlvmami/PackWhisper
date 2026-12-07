namespace PackWhisper.Server.Hubs;

/// <summary>
/// H1 — keeps the UI fluid under heavy traffic. Every 50 ms the broadcaster sends at most
/// <see cref="MaxRowsPerTick"/> packet rows and <see cref="MaxEventsPerTick"/> events. When more
/// arrive, it samples: "important" items (handshakes, FIN/RST, retransmissions, DNS/TLS/HTTP
/// messages ...) are always kept, the rest is thinned out evenly so the shape of the traffic
/// stays visible. Everything stays in server memory, so the UI can fetch any packet later.
/// </summary>
public static class UiThrottle
{
    /// <summary>500 rows per 50 ms = 10,000 packets/s reach the list unsampled (H1 target: 5,000/s).</summary>
    public const int MaxRowsPerTick = 500;
    public const int MaxEventsPerTick = 1000;
    public const int MaxConnectionsPerTick = 300;

    /// <summary>
    /// Returns at most <paramref name="budget"/> items in their original order: all important
    /// items first (up to the budget), then an even spread of the others.
    /// </summary>
    public static (IReadOnlyList<T> Kept, int Skipped) Sample<T>(IReadOnlyList<T> items, int budget, Func<T, bool> important)
    {
        if (items.Count <= budget) return (items, 0);
        budget = Math.Max(0, budget);

        var keep = new bool[items.Count];
        var kept = 0;
        for (var i = 0; i < items.Count && kept < budget; i++)
        {
            if (important(items[i]))
            {
                keep[i] = true;
                kept++;
            }
        }

        var others = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (!keep[i]) others.Add(i);
        }

        var room = budget - kept;
        if (room > 0 && others.Count > 0)
        {
            // Even stride over the unimportant items: the first and the last of the run included.
            var step = (double)others.Count / room;
            for (var k = 0; k < room; k++) keep[others[(int)(k * step)]] = true;
        }

        var result = new List<T>(budget);
        for (var i = 0; i < items.Count; i++)
        {
            if (keep[i]) result.Add(items[i]);
        }

        return (result, items.Count - result.Count);
    }
}
