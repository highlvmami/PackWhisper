using System.Net;
using System.Net.NetworkInformation;

namespace PackWhisper.Tools.Net;

/// <summary>One echo attempt. RttMs is null when nothing came back; Status is a short i18n suffix.</summary>
public sealed record PingReply(double? RttMs, string Status, string? From, int? Ttl);

/// <summary>Sends one ICMP echo. Injectable so tests never touch the network.</summary>
public interface IPinger
{
    Task<PingReply> SendAsync(IPAddress target, int ttl, int size, int timeoutMs, CancellationToken ct);
}

public sealed class SystemPinger : IPinger
{
    public async Task<PingReply> SendAsync(IPAddress target, int ttl, int size, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var ping = new Ping();
            var buf = new byte[Math.Clamp(size, 0, PingTools.MaxSize)];
            var options = new PingOptions(Math.Clamp(ttl, 1, 255), true);
            var r = await ping.SendPingAsync(target, timeoutMs, buf, options).WaitAsync(ct);
            return r.Status switch
            {
                IPStatus.Success => new PingReply(r.RoundtripTime, "ok", r.Address?.ToString(), r.Options?.Ttl),
                IPStatus.TtlExpired or IPStatus.TimeExceeded => new PingReply(r.RoundtripTime, "ttl", r.Address?.ToString(), null),
                IPStatus.TimedOut => new PingReply(null, "timeout", null, null),
                IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable => new PingReply(null, "unreachable", r.Address?.ToString(), null),
                _ => new PingReply(null, "error", null, null),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return new PingReply(null, "error", null, null); }
    }
}

public sealed record PingStats(int Sent, int Received, double LossPercent, double? Min, double? Avg, double? Max, double? Jitter, double? StdDev);
public sealed record PingRun(string Target, string Address, IReadOnlyList<PingReply> Replies, PingStats Stats);
public sealed record TraceHop(int Hop, IReadOnlyList<PingReply> Probes, string? Address, double? AvgMs, bool Silent);
public sealed record TraceRun(string Target, string Address, IReadOnlyList<TraceHop> Hops, bool Reached);

public static class PingTools
{
    public const int MaxCount = 50, MinIntervalMs = 200, MaxSize = 1400, MaxHops = 30, ProbesPerHop = 3, MaxSilentHops = 6;

    public static async Task<PingRun> PingAsync(IPinger pinger, IPAddress address, string target, int count, int intervalMs, int size, int timeoutMs, CancellationToken ct)
    {
        count = Math.Clamp(count, 1, MaxCount);
        intervalMs = Math.Max(intervalMs, MinIntervalMs);
        var replies = new List<PingReply>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                if (i > 0) await Task.Delay(intervalMs, ct);
                replies.Add(await pinger.SendAsync(address, 128, size, timeoutMs, ct));
            }
        }
        catch (OperationCanceledException) { }
        return new PingRun(target, address.ToString(), replies, Stats(replies));
    }

    public static PingStats Stats(IReadOnlyList<PingReply> replies)
    {
        var rtts = replies.Where(r => r.Status == "ok" && r.RttMs.HasValue).Select(r => r.RttMs!.Value).ToList();
        var sent = replies.Count;
        var loss = sent == 0 ? 0 : (sent - rtts.Count) * 100.0 / sent;
        if (rtts.Count == 0) return new PingStats(sent, 0, loss, null, null, null, null, null);
        var avg = rtts.Average();
        var sd = Math.Sqrt(rtts.Sum(x => (x - avg) * (x - avg)) / rtts.Count);
        double jitter = 0;
        for (var i = 1; i < rtts.Count; i++) jitter += Math.Abs(rtts[i] - rtts[i - 1]);
        jitter = rtts.Count > 1 ? jitter / (rtts.Count - 1) : 0;
        return new PingStats(sent, rtts.Count, loss, rtts.Min(), avg, rtts.Max(), jitter, sd);
    }

    public static async Task<TraceRun> TraceAsync(IPinger pinger, IPAddress address, string target, int maxHops, int timeoutMs, CancellationToken ct, Action<TraceHop>? onHop = null)
    {
        maxHops = Math.Clamp(maxHops, 1, MaxHops);
        var hops = new List<TraceHop>();
        var silent = 0;
        var reached = false;
        try
        {
            for (var ttl = 1; ttl <= maxHops && !reached; ttl++)
            {
                var probes = new List<PingReply>();
                for (var p = 0; p < ProbesPerHop; p++) probes.Add(await pinger.SendAsync(address, ttl, 32, timeoutMs, ct));
                var answered = probes.Where(x => x.From != null).ToList();
                var rtts = probes.Where(x => x.RttMs.HasValue).Select(x => x.RttMs!.Value).ToList();
                var hop = new TraceHop(ttl, probes, answered.FirstOrDefault()?.From, rtts.Count > 0 ? rtts.Average() : null, answered.Count == 0);
                hops.Add(hop);
                onHop?.Invoke(hop);
                reached = probes.Any(x => x.Status == "ok");
                silent = hop.Silent ? silent + 1 : 0;
                if (silent >= MaxSilentHops) break;
            }
        }
        catch (OperationCanceledException) { }
        return new TraceRun(target, address.ToString(), hops, reached);
    }
}
