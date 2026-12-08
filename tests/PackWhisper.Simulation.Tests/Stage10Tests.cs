using PackWhisper.Simulation;

namespace PackWhisper.Simulation.Tests;

public class RoutingTests
{
    private static RouteEntry Row(RoutingStep step, string router, string dest) =>
        step.Tables.First(t => t.Router == router).Entries.First(e => e.Dest == dest);

    [Fact]
    public void Link_state_finds_shortest_paths_from_the_source()
    {
        var result = RoutingSimulator.Run(new RoutingParams(Algorithm: RoutingAlgorithm.LinkState, Source: "A"));
        var last = result.Steps.Last();
        Assert.Equal(1, Row(last, "A", "B").Cost);
        Assert.Equal(2, Row(last, "A", "C").Cost);
        Assert.Equal("B", Row(last, "A", "C").NextHop);
        Assert.Equal("D", Row(last, "A", "D").NextHop);
        Assert.All(last.Tables[0].Entries, e => Assert.True(e.Settled));
    }

    [Fact]
    public void Dijkstra_settles_routers_in_order_of_distance()
    {
        var result = RoutingSimulator.Run(new RoutingParams(Algorithm: RoutingAlgorithm.LinkState));
        var settled = result.Steps.Where(s => s.Phase == "settle").SelectMany(s => s.Highlight).ToList();
        Assert.Equal(["A", "B", "D", "C"], settled);
    }

    [Fact]
    public void Link_state_after_a_failure_reports_the_cut_off_router_as_unreachable()
    {
        var result = RoutingSimulator.Run(new RoutingParams(Algorithm: RoutingAlgorithm.LinkState, BreakA: "B", BreakB: "C"));
        Assert.Contains(result.Steps, s => s.Phase == "break");
        Assert.True(Row(result.Steps.Last(), "A", "C").Cost >= RoutingParams.Infinity);
    }

    [Fact]
    public void Distance_vector_converges_to_the_same_costs()
    {
        var result = RoutingSimulator.Run(new RoutingParams());
        Assert.True(result.Converged);
        var last = result.Steps.Last();
        Assert.Equal(2, Row(last, "A", "C").Cost);
        Assert.Equal(3, Row(last, "D", "C").Cost);
        Assert.Equal("A", Row(last, "D", "C").NextHop);
    }

    [Fact]
    public void Without_poisoned_reverse_a_failure_counts_to_infinity_slowly()
    {
        var plain = RoutingSimulator.Run(new RoutingParams(BreakA: "B", BreakB: "C"));
        var poisoned = RoutingSimulator.Run(new RoutingParams(BreakA: "B", BreakB: "C", PoisonedReverse: true));
        Assert.Contains(plain.Steps, s => s.Key == "sim.route.dvCounting");
        Assert.True(plain.Converged);
        Assert.True(Row(plain.Steps.Last(), "B", "C").Cost >= RoutingParams.Infinity);
        // The costs of B -> C climb through 3, 5, 7 ... before reaching infinity.
        var costs = plain.Steps.SelectMany(s => s.Changes).Where(c => c.Router == "B" && c.Dest == "C").Select(c => c.NewCost).ToList();
        Assert.Contains(3, costs);
        Assert.True(plain.Rounds > poisoned.Rounds + 5, $"{plain.Rounds} vs {poisoned.Rounds}");
        Assert.DoesNotContain(poisoned.Steps, s => s.Key == "sim.route.dvCounting" && s.Changes.Any(c => c.NewCost is > 3 and < RoutingParams.Infinity));
    }

    [Fact]
    public void Bad_input_is_cleaned_up()
    {
        var result = RoutingSimulator.Run(new RoutingParams(Nodes: [new("X", 0, 0), new("X", 1, 1), new("Y", 2, 2)], Links: [new("X", "Y", 99), new("X", "X", 1), new("X", "Z", 1)], Source: "nope"));
        Assert.Equal(["X", "Y"], result.Params.Nodes!.Select(n => n.Id));
        Assert.Single(result.Params.Links!);
        Assert.Equal(15, result.Params.Links![0].Cost);
        Assert.Equal("X", result.Params.Source);
    }
}

public class NatTests
{
    [Fact]
    public void Outgoing_packets_get_a_public_port_and_replies_find_their_way_back()
    {
        var r = NatSimulator.Run(new NatParams());
        Assert.True(r.Stats.MappingsCreated >= 8);
        var first = r.Steps.First(s => s.Key == "sim.nat.outNew");
        Assert.StartsWith("203.0.113.5:", first.Packet!.TranslatedSource);
        Assert.Contains(r.Steps, s => s.Key == "sim.nat.inMatch" && s.Packet!.TranslatedDestination!.StartsWith("192.168.1."));
    }

    [Fact]
    public void Unsolicited_and_late_packets_are_dropped_and_idle_entries_expire()
    {
        var r = NatSimulator.Run(new NatParams(IdleTimeoutS: 10));
        Assert.Contains(r.Steps, s => s.Key == "sim.nat.inProbe" && s.Packet!.Outcome == "dropped");
        Assert.Contains(r.Steps, s => s.Key == "sim.nat.inLate");
        Assert.True(r.Stats.Expired > 0);
        Assert.Empty(r.Steps.Last().Table);
    }

    [Fact]
    public void External_ports_are_unique_among_live_entries()
    {
        var r = NatSimulator.Run(new NatParams(Hosts: 4, Flows: 20));
        foreach (var step in r.Steps) Assert.Equal(step.Table.Count, step.Table.Select(e => e.ExternalPort).Distinct().Count());
    }

    [Fact]
    public void Same_seed_same_result()
    {
        Assert.Equal(NatSimulator.Run(new NatParams(Seed: 5)).Steps.Select(s => s.Key), NatSimulator.Run(new NatParams(Seed: 5)).Steps.Select(s => s.Key));
    }

    [Fact]
    public void Bad_numbers_are_limited()
    {
        var p = new NatParams(Hosts: 99, Flows: -1, PublicIp: "nonsense", PortStart: 5, IdleTimeoutS: double.NaN).Normalize();
        Assert.Equal((8, 1, "203.0.113.5", 1024, 30), (p.Hosts, p.Flows, p.PublicIp, p.PortStart, p.IdleTimeoutS));
    }
}

public class SwitchTests
{
    [Fact]
    public void First_frame_is_flooded_and_the_source_is_learned()
    {
        var r = SwitchSimulator.Run(new SwitchParams(MoveHost: false));
        var first = r.Steps.First(s => s.Frame is not null);
        Assert.Equal("learn", first.Action);
        var flood = r.Steps.First(s => s.Action is "flood");
        Assert.Equal(r.Params.Ports - 1, flood.OutPorts.Count);
        Assert.DoesNotContain(flood.Frame!.InPort, flood.OutPorts);
    }

    [Fact]
    public void Known_destinations_are_forwarded_to_one_port_only()
    {
        var r = SwitchSimulator.Run(new SwitchParams(Frames: 60, MoveHost: false, AgingS: 600));
        Assert.True(r.Stats.Forwards > 0);
        Assert.All(r.Steps.Where(s => s.Action == "forward"), s => Assert.Single(s.OutPorts));
        Assert.True(r.Stats.Floods < r.Stats.Forwards + r.Stats.Floods);
    }

    [Fact]
    public void Entries_expire_after_the_aging_time()
    {
        var r = SwitchSimulator.Run(new SwitchParams(Frames: 40, AgingS: 2));
        Assert.True(r.Stats.Expired > 0);
    }

    [Fact]
    public void A_moved_host_is_relearned_on_its_new_port()
    {
        var r = SwitchSimulator.Run(new SwitchParams(Frames: 60, AgingS: 600, MoveHost: true));
        Assert.Equal(1, r.Stats.Moves);
    }

    [Fact]
    public void Deterministic()
    {
        Assert.Equal(SwitchSimulator.Run(new SwitchParams(Seed: 3)).Steps.Select(s => s.Key), SwitchSimulator.Run(new SwitchParams(Seed: 3)).Steps.Select(s => s.Key));
    }
}

public class MacTests
{
    [Fact]
    public void Throughput_ranks_csma_cd_above_slotted_above_pure_aloha_at_high_load()
    {
        var r = MacSimulator.Run(new MacParams(Load: 1));
        var at1 = r.Sweep.First(s => s.Load == 1.0);
        Assert.True(at1.CsmaCd > at1.SlottedAloha, $"{at1.CsmaCd} {at1.SlottedAloha}");
        Assert.True(at1.SlottedAloha > at1.PureAloha, $"{at1.SlottedAloha} {at1.PureAloha}");
    }

    [Fact]
    public void Slotted_aloha_is_about_twice_as_good_as_pure_at_the_peak()
    {
        var r = MacSimulator.Run(new MacParams());
        Assert.InRange(r.Sweep.Max(s => s.PureAloha), 0.10, 0.25);
        Assert.InRange(r.Sweep.Max(s => s.SlottedAloha), 0.25, 0.45);
    }

    [Theory]
    [InlineData(MacProtocol.PureAloha)]
    [InlineData(MacProtocol.SlottedAloha)]
    [InlineData(MacProtocol.CsmaCd)]
    public void Trace_shows_successes_and_collisions(MacProtocol protocol)
    {
        var r = MacSimulator.Run(new MacParams(protocol, Load: 1.5, Stations: 12));
        Assert.Contains(r.Trace, s => s.Outcome == "success");
        Assert.Contains(r.Trace, s => s.Outcome is "collision" or "jam");
        Assert.All(r.Trace, s => Assert.True(s.EndTick <= MacParams.TraceTicks));
        Assert.Equal(protocol, r.Params.Protocol);
    }

    [Fact]
    public void Csma_cd_backs_off_with_growing_windows()
    {
        var r = MacSimulator.Run(new MacParams(MacProtocol.CsmaCd, Load: 3, Stations: 20));
        var maxima = r.Events.Where(e => e.Key == "sim.mac.backoffCsma").Select(e => int.Parse(e.Args["max"])).ToList();
        Assert.Contains(1, maxima);
        Assert.Contains(3, maxima);
    }

    [Fact]
    public void Deterministic()
    {
        Assert.Equal(MacSimulator.Run(new MacParams(Seed: 4)).Stats, MacSimulator.Run(new MacParams(Seed: 4)).Stats);
    }
}

public class DnsCacheTests
{
    [Fact]
    public void A_second_query_is_a_cache_hit_and_much_faster()
    {
        var r = DnsCacheSimulator.Run(new DnsCacheParams());
        Assert.Equal("miss", r.Steps[0].Kind);
        Assert.Equal(3, r.Steps[0].UpstreamQueries);
        Assert.Equal(130, r.Steps[0].LatencyMs);
        Assert.Equal("hit", r.Steps[1].Kind);
        Assert.Equal(10, r.Steps[1].LatencyMs);
    }

    [Fact]
    public void Known_delegations_make_later_misses_cheaper()
    {
        var r = DnsCacheSimulator.Run(new DnsCacheParams());
        var mail = r.Steps.First(s => s.Name == "mail.example.com");
        Assert.Equal(1, mail.UpstreamQueries);
        Assert.Equal(["auth"], mail.Path);
        var org = r.Steps.First(s => s.Name == "www.example.org");
        Assert.Equal(["root", "tld", "auth"], org.Path);
    }

    [Fact]
    public void An_answer_whose_ttl_ran_out_is_asked_again()
    {
        var r = DnsCacheSimulator.Run(new DnsCacheParams());
        var step = r.Steps.First(s => s.AtS == 75);
        Assert.Equal("expired", step.Kind);
        Assert.Equal(1, step.UpstreamQueries);
    }

    [Fact]
    public void Tld_delegations_outlive_answers()
    {
        var r = DnsCacheSimulator.Run(new DnsCacheParams(DelegationTtlS: 10, Queries: [new(0, "a.example.net"), new(30, "b.example.net")]));
        Assert.Equal(3, r.Steps[1].UpstreamQueries);
    }

    [Fact]
    public void Per_query_ttl_overrides_the_default_and_bad_names_are_dropped()
    {
        var p = new DnsCacheParams(Queries: [new(0, "x.example.com", 5), new(10, "x.example.com"), new(1, "not a name"), new(2, "localhost")]).Normalize();
        Assert.Equal(2, p.Queries!.Count);
        var r = DnsCacheSimulator.Run(p);
        Assert.Equal("expired", r.Steps[1].Kind);
    }

    [Fact]
    public void Stats_average_hits_and_misses()
    {
        var r = DnsCacheSimulator.Run(new DnsCacheParams());
        Assert.True(r.Stats.AverageHitMs < r.Stats.AverageMissMs);
        Assert.Equal(8, r.Stats.Hits + r.Stats.Misses);
    }
}

public class HttpTests
{
    private static HttpParams Page(double loss = 0) => new(Resources: 30, AverageKb: 15, RttMs: 80, BandwidthMbps: 100, LossRate: loss);

    [Fact]
    public void Multiplexing_beats_waiting_in_line_for_many_small_files()
    {
        var race = HttpSimulator.Race(Page());
        Assert.True(race.All(r => r.Stats.Completed));
        Assert.True(race[1].Stats.LoadMs < race[0].Stats.LoadMs, $"{race[1].Stats.LoadMs} {race[0].Stats.LoadMs}");
    }

    [Fact]
    public void Http3_has_the_shortest_setup_and_zero_rtt_removes_it()
    {
        var race = HttpSimulator.Race(Page());
        Assert.True(race[2].Stats.SetupMs < race[1].Stats.SetupMs);
        Assert.Equal(0, HttpSimulator.Run(Page() with { ZeroRtt = true }, HttpVersion.Http3).Stats.SetupMs);
        Assert.Equal(race[1].Stats.SetupMs + 80, HttpSimulator.Run(Page() with { Tls12 = true }, HttpVersion.Http2).Stats.SetupMs);
    }

    [Fact]
    public void Under_loss_http3_stalls_only_one_file_so_it_finishes_before_http2()
    {
        var p = Page(0.03) with { AverageKb = 80, BandwidthMbps = 50 };
        var h2 = HttpSimulator.Run(p, HttpVersion.Http2);
        var h3 = HttpSimulator.Run(p, HttpVersion.Http3);
        Assert.True(h2.Stats.Stalls > 0);
        Assert.True(h3.Stats.LoadMs < h2.Stats.LoadMs, $"{h3.Stats.LoadMs} {h2.Stats.LoadMs}");
        Assert.Contains(h2.Events, e => e.Key == "sim.http.stallTcp");
        Assert.Contains(h3.Events, e => e.Key == "sim.http.stallStream");
    }

    [Fact]
    public void Http11_uses_several_connections_and_the_others_one()
    {
        var race = HttpSimulator.Race(Page());
        Assert.Equal(6, race[0].Transfers.Select(t => t.Connection).Distinct().Count());
        Assert.Single(race[1].Transfers.Select(t => t.Connection).Distinct());
    }

    [Fact]
    public void Resources_are_only_requested_after_the_html_arrived()
    {
        foreach (var r in HttpSimulator.Race(Page()))
            Assert.All(r.Transfers.Skip(1), t => Assert.True(t.RequestMs >= r.Stats.HtmlDoneMs - 1));
    }

    [Fact]
    public void A_retransmitted_packet_gets_its_own_luck_so_loads_finish_even_with_loss()
    {
        // With the default page and 1% loss a lost packet must not be lost again at the same place forever.
        foreach (var r in HttpSimulator.Race(new HttpParams()))
        {
            Assert.True(r.Stats.Completed, r.Version.ToString());
            Assert.InRange(r.Stats.Stalls, 0, 200);
            Assert.True(r.Stats.LoadMs < 10_000, $"{r.Version} {r.Stats.LoadMs}");
        }
    }

    [Fact]
    public void Same_losses_in_every_protocol_and_deterministic()
    {
        var a = HttpSimulator.Race(Page(0.02));
        var b = HttpSimulator.Race(Page(0.02));
        Assert.Equal(a.Select(r => r.Stats), b.Select(r => r.Stats));
    }
}

public class Stage10ScenarioTests
{
    [Fact]
    public void New_kinds_round_trip_through_a_scenario_file()
    {
        var scenario = new Scenario(ScenarioKinds.Routing, "count to infinity", Routing: new RoutingParams(BreakA: "B", BreakB: "C", PoisonedReverse: true),
            Dns: new DnsCacheParams(TtlS: 5), Http: new HttpParams(Resources: 7));
        var json = ScenarioFile.Serialize(scenario);
        var back = ScenarioFile.Parse(json).Scenario!;
        Assert.Equal("routing", back.Kind);
        Assert.True(back.Routing!.PoisonedReverse);
        Assert.Equal("B", back.Routing.BreakA);
        Assert.Equal(5, back.Dns!.TtlS);
        Assert.Equal(7, back.Http!.Resources);
        Assert.Equal(14, back.Switch!.Frames);
    }

    [Fact]
    public void Older_scenario_files_without_the_new_sections_still_open()
    {
        var old = "{\"format\":\"pwscenario\",\"version\":1,\"kind\":\"race\",\"name\":\"old\",\"algorithm\":\"reno\",\"tcp\":{},\"arq\":{}}";
        var r = ScenarioFile.Parse(old);
        Assert.NotNull(r.Scenario);
        Assert.Equal(20, r.Scenario!.Http!.Resources);
    }
}
