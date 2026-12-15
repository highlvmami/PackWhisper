using PackWhisper.Plugin.Abstractions;

namespace ExampleResetCounter;

/// <summary>Counts connection resets. Shows how an analyzer receives events and reports an insight.</summary>
public sealed class ResetCounterAnalyzer : IInsightAnalyzer
{
    private readonly object _gate = new();
    private int _resets;
    private DateTimeOffset _last;

    public AnalyzerDescriptor Descriptor { get; } = new("example.reset-counter", "Reset counter", "1.0.0");

    public void OnEvent(NetEvent netEvent)
    {
        if (netEvent.Kind != NetEventKind.TcpReset) return;
        lock (_gate)
        {
            _resets++;
            _last = netEvent.Timestamp;
        }
    }

    public IReadOnlyList<Insight> GetInsights()
    {
        lock (_gate)
        {
            if (_resets == 0) return [];
            return
            [
                new Insight(Descriptor.Id, InsightLevel.Info, _last, "example.resets",
                    new Dictionary<string, string> { ["count"] = _resets.ToString() }),
            ];
        }
    }

    public void Reset()
    {
        lock (_gate) { _resets = 0; _last = default; }
    }
}
