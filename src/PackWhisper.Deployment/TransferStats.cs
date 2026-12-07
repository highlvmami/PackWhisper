namespace PackWhisper.Deployment;

/// <summary>Snapshot for progress UIs: "indirilen / toplam MB, hız, kalan süre".</summary>
public readonly record struct TransferProgress(
    long BytesDone,
    long BytesTotal,
    double BytesPerSecond,
    TimeSpan Elapsed,
    TimeSpan? Remaining,
    string? CurrentItem)
{
    public double Fraction => BytesTotal > 0 ? PackWhisper.Core.Compat.NetCompat.Clamp((double)BytesDone / BytesTotal, 0, 1) : 0;
}

/// <summary>
/// Measures speed with an exponential moving average so the ETA does not jump around
/// on every chunk. Time is injected for deterministic tests.
/// </summary>
public sealed class TransferStats
{
    private readonly Func<TimeSpan> _clock;
    private readonly TimeSpan _start;
    private TimeSpan _lastSample;
    private long _lastBytes;
    private double _speed;

    public TransferStats(long total, Func<TimeSpan>? clock = null)
    {
        Total = total;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _clock = clock ?? (() => sw.Elapsed);
        _start = _clock();
        _lastSample = _start;
    }

    public long Total { get; private set; }
    public long Done { get; private set; }

    public void AddTotal(long bytes) => Total += bytes;

    public TransferProgress Report(long bytesDone, string? item = null)
    {
        Done = bytesDone;
        var now = _clock();
        var dt = (now - _lastSample).TotalSeconds;
        if (dt >= 0.25)
        {
            var instant = (bytesDone - _lastBytes) / dt;
            _speed = _speed == 0 ? instant : 0.7 * _speed + 0.3 * instant;
            _lastSample = now;
            _lastBytes = bytesDone;
        }

        TimeSpan? remaining = _speed > 1 && Total > bytesDone ? TimeSpan.FromSeconds((Total - bytesDone) / _speed) : null;
        return new TransferProgress(bytesDone, Total, _speed, now - _start, remaining, item);
    }

    /// <summary>"Tahmini indirme süresi" for the installer before anything is downloaded.</summary>
    public static TimeSpan? Estimate(long bytes, double bytesPerSecond) =>
        bytesPerSecond > 0 ? TimeSpan.FromSeconds(bytes / bytesPerSecond) : null;
}
