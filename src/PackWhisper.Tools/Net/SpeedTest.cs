using System.Diagnostics;

namespace PackWhisper.Tools.Net;

/// <summary>What the speed test needs from the network; a fake replaces it in tests.</summary>
public interface ISpeedTransport
{
    /// <summary>One small request; returns the round trip in milliseconds.</summary>
    Task<double> LatencyAsync(CancellationToken ct);

    /// <summary>Downloads up to <paramref name="bytes"/>, reporting what arrived. Returns when done or cancelled.</summary>
    Task DownloadAsync(long bytes, Action<long> received, CancellationToken ct);

    /// <summary>Uploads <paramref name="bytes"/> in one request, reporting what was sent.</summary>
    Task UploadAsync(long bytes, Action<long> sent, CancellationToken ct);
}

public sealed record LatencyStats(double MedianMs, double JitterMs, double MaxMs, int Samples);

public sealed record SpeedResult(
    double DownloadMbps, double UploadMbps, LatencyStats Idle, LatencyStats? LoadedDown, LatencyStats? LoadedUp,
    double? BufferbloatMs, string Grade, string? Error);

/// <summary>
/// Item 2: download and upload speed and, more usefully, how much the delay grows while the line is busy ("bufferbloat").
/// Latency is sampled before the transfers and during each of them; the growth decides the grade.
/// </summary>
public sealed class SpeedTest(ISpeedTransport transport)
{
    public int Streams { get; init; } = 4;
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(6);
    public const long ChunkBytes = 25_000_000;

    public async Task<SpeedResult> RunAsync(CancellationToken ct)
    {
        try
        {
            var idle = await SampleAsync(5, ct);
            var (down, loadedDown) = await TransferAsync(download: true, ct);
            var (up, loadedUp) = await TransferAsync(download: false, ct);
            var worst = Math.Max(loadedDown?.MedianMs ?? 0, loadedUp?.MedianMs ?? 0);
            double? bloat = loadedDown is null && loadedUp is null ? null : Math.Max(0, worst - idle.MedianMs);
            return new SpeedResult(down, up, idle, loadedDown, loadedUp, bloat, Grade(bloat), null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException or InvalidOperationException)
        {
            var empty = new LatencyStats(0, 0, 0, 0);
            return new SpeedResult(0, 0, empty, null, null, null, "-", ex.Message);
        }
    }

    /// <summary>Grades from the extra delay under load (the usual scale: under 5 ms A+, under 30 A, under 60 B, under 200 C, under 400 D, else F).</summary>
    public static string Grade(double? bloatMs) => bloatMs switch
    {
        null => "-",
        < 5 => "A+",
        < 30 => "A",
        < 60 => "B",
        < 200 => "C",
        < 400 => "D",
        _ => "F",
    };

    public static LatencyStats Stats(IReadOnlyList<double> samples)
    {
        if (samples.Count == 0) return new LatencyStats(0, 0, 0, 0);
        var sorted = samples.OrderBy(x => x).ToList();
        var median = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
        double jitter = 0;
        for (var i = 1; i < samples.Count; i++) jitter += Math.Abs(samples[i] - samples[i - 1]);
        jitter = samples.Count > 1 ? jitter / (samples.Count - 1) : 0;
        return new LatencyStats(Math.Round(median, 1), Math.Round(jitter, 1), Math.Round(sorted[^1], 1), samples.Count);
    }

    private async Task<LatencyStats> SampleAsync(int count, CancellationToken ct)
    {
        var list = new List<double>();
        for (var i = 0; i < count; i++) list.Add(await transport.LatencyAsync(ct));
        return Stats(list);
    }

    private async Task<(double Mbps, LatencyStats? Loaded)> TransferAsync(bool download, CancellationToken ct)
    {
        long total = 0;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(Duration);
        var clock = Stopwatch.StartNew();
        void Add(long n) => Interlocked.Add(ref total, n);
        var workers = Enumerable.Range(0, Streams).Select(_ => Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    if (download) await transport.DownloadAsync(ChunkBytes, Add, stop.Token);
                    else await transport.UploadAsync(ChunkBytes / 5, Add, stop.Token);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }, CancellationToken.None)).ToList();

        var loaded = new List<double>();
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(1000, Duration.TotalMilliseconds / 4)), stop.Token);
            while (!stop.IsCancellationRequested)
            {
                try { loaded.Add(await transport.LatencyAsync(stop.Token)); }
                catch (OperationCanceledException) { break; }
            }
        }
        catch (OperationCanceledException) { }

        await Task.WhenAll(workers);
        ct.ThrowIfCancellationRequested();
        var seconds = Math.Max(0.001, clock.Elapsed.TotalSeconds);
        var mbps = Math.Round(total * 8 / 1_000_000.0 / seconds, 1);
        return (mbps, loaded.Count > 0 ? Stats(loaded) : null);
    }
}

/// <summary>The real transport: Cloudflare's public speed test endpoints (nothing but the test data is exchanged).</summary>
public sealed class CloudflareSpeedTransport : ISpeedTransport, IDisposable
{
    public const string Host = "https://speed.cloudflare.com";
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<double> LatencyAsync(CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        using var r = await _http.GetAsync($"{Host}/__down?bytes=0", HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        return clock.Elapsed.TotalMilliseconds;
    }

    public async Task DownloadAsync(long bytes, Action<long> received, CancellationToken ct)
    {
        using var r = await _http.GetAsync($"{Host}/__down?bytes={bytes}", HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        using var s = await r.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[65536];
        int n;
        while ((n = await s.ReadAsync(buffer, ct)) > 0) received(n);
    }

    public async Task UploadAsync(long bytes, Action<long> sent, CancellationToken ct)
    {
        using var content = new CountingContent(bytes, sent);
        using var r = await _http.PostAsync($"{Host}/__up", content, ct);
        r.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http.Dispose();

    private sealed class CountingContent(long length, Action<long> sent) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            var chunk = new byte[65536];
            for (long left = length; left > 0;)
            {
                var n = (int)Math.Min(chunk.Length, left);
                await stream.WriteAsync(chunk.AsMemory(0, n));
                sent(n);
                left -= n;
            }
        }

        protected override bool TryComputeLength(out long l) { l = length; return true; }
    }
}
