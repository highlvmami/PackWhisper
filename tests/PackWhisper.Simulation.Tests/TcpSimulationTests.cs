using PackWhisper.Simulation;

namespace PackWhisper.Simulation.Tests;

/// <summary>Checks the congestion-control model against the behaviour described in Kurose &amp; Ross §3.6-3.7 (D1, D2).</summary>
public class TcpSimulationTests
{
    private static readonly TcpParams Clean = new(Segments: 300, RttMs: 100, LossRate: 0, BandwidthMbps: 100, BufferPackets: 1000, InitialSsthresh: 64);

    [Fact]
    public void Slow_start_doubles_the_window_every_round_trip()
    {
        var r = TcpSimulator.Run(Clean with { InitialSsthresh = 1000 }, TcpAlgorithm.Reno);
        double At(double ms) => r.Points.Last(p => p.TimeMs <= ms).Cwnd;
        // cwnd is 1 at the start; after about n RTTs it is about 2^n (a little behind because ACKs arrive spread out).
        Assert.InRange(At(1.0 * 100 + 60), 2, 4.5);
        Assert.InRange(At(3.0 * 100 + 60), 8, 18);
        Assert.Equal(0, r.Stats.Retransmissions);
        Assert.True(r.Stats.Completed);
    }

    [Fact]
    public void Congestion_avoidance_adds_about_one_segment_per_round_trip()
    {
        var r = TcpSimulator.Run(Clean with { Segments = 1500, InitialSsthresh = 10 }, TcpAlgorithm.Reno);
        var ca = r.Points.Where(p => p.Phase == TcpPhase.CongestionAvoidance).ToList();
        Assert.NotEmpty(ca);
        var first = ca.First();
        var later = ca.Last(p => p.TimeMs <= first.TimeMs + 1000); // ten RTTs on
        Assert.InRange(later.Cwnd - first.Cwnd, 6, 12);
    }

    [Fact]
    public void Reno_halves_and_recovers_after_three_duplicate_acks()
    {
        var r = TcpSimulator.Run(Clean with { LossRate = 0.01, Seed = 7, Segments = 600 }, TcpAlgorithm.Reno);
        Assert.True(r.Stats.FastRetransmits > 0);
        var fr = r.Events.First(e => e.Kind == "fastRetransmit");
        Assert.Equal(fr.Ssthresh + 3, fr.Cwnd, 1); // Reno: cwnd = ssthresh + 3 MSS
        var enter = r.Events.First(e => e.Kind == "phase" && e.Phase == TcpPhase.FastRecovery);
        var leave = r.Events.First(e => e.Kind == "phase" && e.TimeMs > enter.TimeMs && e.Phase == TcpPhase.CongestionAvoidance);
        Assert.Equal(enter.Ssthresh, leave.Cwnd, 1); // fast recovery ends with cwnd = ssthresh
        Assert.True(r.Stats.Completed);
    }

    [Fact]
    public void Tahoe_restarts_from_one_segment_where_reno_does_not()
    {
        var p = Clean with { LossRate = 0.01, Seed = 7, Segments = 600 };
        var tahoe = TcpSimulator.Run(p, TcpAlgorithm.Tahoe);
        var reno = TcpSimulator.Run(p, TcpAlgorithm.Reno);
        var t = tahoe.Events.First(e => e.Kind == "fastRetransmit");
        Assert.Equal(1, t.Cwnd);
        Assert.DoesNotContain(tahoe.Events, e => e.Phase == TcpPhase.FastRecovery);
        var r = reno.Events.First(e => e.Kind == "fastRetransmit");
        Assert.True(r.Cwnd >= 5);
    }

    [Fact]
    public void A_timeout_sets_the_window_to_one_and_halves_ssthresh()
    {
        // Almost everything is lost, so duplicate ACKs cannot happen and the timer has to fire.
        var r = TcpSimulator.Run(new TcpParams(Segments: 20, RttMs: 50, LossRate: 0.45, Seed: 3, InitialCwnd: 1, InitialSsthresh: 16), TcpAlgorithm.Reno);
        Assert.True(r.Stats.Timeouts > 0);
        var t = r.Events.First(e => e.Kind == "timeout");
        Assert.Equal(1, t.Cwnd);
        Assert.Equal(TcpPhase.SlowStart, t.Phase);
        Assert.True(t.Ssthresh >= 2);
    }

    [Fact]
    public void A_small_buffer_makes_the_queue_drop_packets_and_the_window_sawtooth()
    {
        var r = TcpSimulator.Run(new TcpParams(Segments: 2000, RttMs: 100, BandwidthMbps: 10, BufferPackets: 20, InitialSsthresh: 1000), TcpAlgorithm.Reno);
        Assert.True(r.Stats.QueueDrops > 0);
        Assert.True(r.Stats.FastRetransmits + r.Stats.Timeouts > 1);
        Assert.True(r.Stats.Completed);
    }

    [Fact]
    public void Same_parameters_and_seed_give_the_identical_trace()
    {
        var p = Clean with { LossRate = 0.02, Seed = 99 };
        var a = TcpSimulator.Run(p, TcpAlgorithm.Cubic);
        var b = TcpSimulator.Run(p, TcpAlgorithm.Cubic);
        Assert.Equal(a.Stats, b.Stats);
        Assert.Equal(a.Events.Count, b.Events.Count);
        Assert.Equal(a.Points, b.Points);
        var c = TcpSimulator.Run(p with { Seed = 100 }, TcpAlgorithm.Cubic);
        Assert.NotEqual(a.Stats.DurationMs, c.Stats.DurationMs);
    }

    [Fact]
    public void The_race_runs_all_three_on_the_same_loss_pattern()
    {
        var results = TcpSimulator.Race(Clean with { LossRate = 0.01, Seed = 5, Segments = 800 });
        Assert.Equal([TcpAlgorithm.Tahoe, TcpAlgorithm.Reno, TcpAlgorithm.Cubic], results.Select(r => r.Algorithm).ToArray());
        Assert.All(results, r => Assert.True(r.Stats.Completed));
        // Tahoe throws away more of its window after every loss, so it is not faster than Reno here.
        Assert.True(results[0].Stats.DurationMs >= results[1].Stats.DurationMs * 0.95);
    }

    [Fact]
    public void Cubic_backs_off_to_seventy_percent_where_reno_halves()
    {
        var p = Clean with { LossRate = 0.01, Seed = 7, Segments = 600 };
        var cubic = TcpSimulator.Run(p, TcpAlgorithm.Cubic).Events.First(e => e.Kind == "fastRetransmit");
        var reno = TcpSimulator.Run(p, TcpAlgorithm.Reno).Events.First(e => e.Kind == "fastRetransmit");
        // Both see the same first loss; cwnd shown includes the +3 of fast recovery.
        var cubicBefore = (cubic.Cwnd - 3) / 0.7;
        var renoBefore = (reno.Cwnd - 3) / 0.5;
        Assert.InRange(cubicBefore / renoBefore, 0.85, 1.15);
        Assert.True(cubic.Ssthresh > reno.Ssthresh);
    }

    [Fact]
    public void Parameters_are_clamped_and_the_trace_stays_bounded()
    {
        var wild = new TcpParams(Segments: 10_000_000, Mss: 1, RttMs: double.NaN, LossRate: 9, BandwidthMbps: 0, BufferPackets: 0, InitialSsthresh: 0, InitialCwnd: 500).Normalize();
        Assert.Equal(5000, wild.Segments);
        Assert.Equal(100, wild.Mss);
        Assert.Equal(100, wild.RttMs);
        Assert.Equal(0.5, wild.LossRate);
        Assert.Equal(1, wild.BufferPackets);
        var r = TcpSimulator.Run(wild with { Segments = 3000 }, TcpAlgorithm.Reno);
        Assert.True(r.Points.Count <= TcpSimulator.MaxPoints);
        Assert.True(r.Events.Count <= TcpSimulator.MaxEvents * 2);
    }

    [Fact]
    public void Events_explain_themselves_with_keys()
    {
        var r = TcpSimulator.Run(Clean with { LossRate = 0.02, Seed = 2 }, TcpAlgorithm.Reno);
        Assert.All(r.Events, e => Assert.StartsWith("sim.tcp.", e.Key));
        Assert.Contains(r.Events, e => e.Key == "sim.tcp.dropRandom" && e.Args.ContainsKey("seq"));
        Assert.Equal("done", r.Events.Last().Kind);
    }
}
