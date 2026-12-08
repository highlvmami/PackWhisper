using PackWhisper.Simulation;

namespace PackWhisper.Simulation.Tests;

/// <summary>Reliable data transfer protocols on a lossy channel (D3, D4; Kurose &amp; Ross §3.4).</summary>
public class ArqSimulationTests
{
    private static readonly ArqParams Clean = new(Segments: 12, WindowSize: 4, RttMs: 100, TxMs: 10, LossRate: 0);

    [Theory]
    [InlineData(ArqProtocol.StopAndWait)]
    [InlineData(ArqProtocol.GoBackN)]
    [InlineData(ArqProtocol.SelectiveRepeat)]
    public void Without_loss_every_packet_is_sent_once(ArqProtocol protocol)
    {
        var r = ArqSimulator.Run(Clean, protocol);
        Assert.True(r.Stats.Completed);
        Assert.Equal(12, r.Stats.Transmissions);
        Assert.Equal(0, r.Stats.Retransmissions);
        Assert.Equal(0, r.Stats.Timeouts);
        Assert.Equal(1.0, r.Stats.Efficiency);
    }

    [Fact]
    public void Stop_and_wait_pays_one_round_trip_per_packet_and_a_window_pipelines()
    {
        var saw = ArqSimulator.Run(Clean, ArqProtocol.StopAndWait);
        var gbn = ArqSimulator.Run(Clean, ArqProtocol.GoBackN);
        // One packet per (tx + RTT) round: 12 × 110 ms.
        Assert.InRange(saw.Stats.DurationMs, 12 * 110 - 5, 12 * 110 + 5);
        // A window of 4 puts four packets into each round trip, so it is about four times faster.
        Assert.InRange(gbn.Stats.DurationMs, 3 * 110 - 10, 3 * 110 + 40);
        Assert.True(gbn.Stats.DurationMs < saw.Stats.DurationMs / 3);
        Assert.Equal(1, saw.Params.WindowSize);
    }

    [Fact]
    public void Stop_and_wait_labels_packets_with_the_alternating_bit()
    {
        var r = ArqSimulator.Run(Clean with { Segments = 3 }, ArqProtocol.StopAndWait);
        Assert.Equal(["pkt0 (bit 0)", "pkt1 (bit 1)", "pkt2 (bit 0)"], r.Packets.Where(p => !p.IsAck).Select(p => p.Label).ToArray());
    }

    [Fact]
    public void A_lost_packet_is_found_by_the_timer_and_sent_again()
    {
        var lossy = Clean with { LossRate = 0.3, Seed = 4 };
        var r = ArqSimulator.Run(lossy, ArqProtocol.StopAndWait);
        Assert.True(r.Stats.Completed);
        Assert.True(r.Stats.DataLost + r.Stats.AckLost > 0);
        Assert.True(r.Stats.Timeouts > 0);
        Assert.True(r.Stats.Retransmissions >= r.Stats.Timeouts);
        Assert.True(r.Stats.DurationMs > 12 * 110);
    }

    [Fact]
    public void A_timeout_shorter_than_the_round_trip_sends_needless_duplicates()
    {
        var r = ArqSimulator.Run(Clean with { Segments = 5, TimeoutMs = 60 }, ArqProtocol.StopAndWait);
        Assert.True(r.Stats.Completed);
        Assert.True(r.Stats.UnnecessaryRetransmissions > 0);
        Assert.Contains(r.Packets, p => !p.IsAck && p.Outcome == "duplicate");
        Assert.Contains(r.Events, e => e.Key == "sim.arq.duplicateSr");
    }

    [Fact]
    public void Go_back_n_discards_out_of_order_packets_and_resends_the_whole_window()
    {
        var p = Clean with { Segments = 20, WindowSize = 6, LossRate = 0.15, Seed = 9 };
        var gbn = ArqSimulator.Run(p, ArqProtocol.GoBackN);
        var sr = ArqSimulator.Run(p, ArqProtocol.SelectiveRepeat);
        Assert.True(gbn.Stats.Completed && sr.Stats.Completed);
        Assert.Contains(gbn.Packets, x => x.Outcome == "discarded");
        // The same packets are lost in both runs, but GBN has to send more of them again.
        Assert.True(gbn.Stats.Retransmissions >= sr.Stats.Retransmissions);
        Assert.Contains(sr.Packets, x => x.Outcome == "buffered");
    }

    [Fact]
    public void Selective_repeat_resends_only_the_lost_packet()
    {
        var p = Clean with { Segments = 20, WindowSize = 6, LossRate = 0.1, Seed = 3 };
        var sr = ArqSimulator.Run(p, ArqProtocol.SelectiveRepeat);
        Assert.True(sr.Stats.Completed);
        // Each data loss costs about one retransmission; GBN costs up to a window.
        Assert.True(sr.Stats.Retransmissions <= sr.Stats.DataLost + sr.Stats.AckLost + sr.Stats.UnnecessaryRetransmissions + 1);
    }

    [Fact]
    public void Runs_are_repeatable_and_compare_uses_one_loss_pattern()
    {
        var p = Clean with { LossRate = 0.2, Seed = 21, Segments = 30 };
        var a = ArqSimulator.Run(p, ArqProtocol.SelectiveRepeat);
        var b = ArqSimulator.Run(p, ArqProtocol.SelectiveRepeat);
        Assert.Equal(a.Stats, b.Stats);
        Assert.Equal(a.Packets, b.Packets);
        var both = ArqSimulator.Compare(p);
        Assert.Equal([ArqProtocol.GoBackN, ArqProtocol.SelectiveRepeat], both.Select(r => r.Protocol).ToArray());
        // First transmission of packet 0 has the same fate in both.
        var first = both.Select(r => r.Packets.First(x => !x.IsAck && x.Seq == 0).ArriveMs is null).Distinct();
        Assert.Single(first);
    }

    [Fact]
    public void Parameters_are_clamped_and_events_explain_themselves()
    {
        var n = new ArqParams(Segments: 0, WindowSize: 999, RttMs: -1, TxMs: 0, LossRate: 5).Normalize();
        Assert.Equal(1, n.Segments);
        Assert.Equal(64, n.WindowSize);
        Assert.Equal(1, n.RttMs);
        Assert.Equal(0.9, n.LossRate);
        var r = ArqSimulator.Run(Clean with { LossRate = 0.3, Seed = 8 }, ArqProtocol.GoBackN);
        Assert.All(r.Events, e => Assert.StartsWith("sim.arq.", e.Key));
        Assert.Equal("done", r.Events.Last().Kind);
    }
}
