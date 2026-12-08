using PackWhisper.Simulation;

namespace PackWhisper.Simulation.Tests;

/// <summary>Scenario files (D6) and presets (D5).</summary>
public class ScenarioTests
{
    [Fact]
    public void A_saved_scenario_opens_as_the_same_scenario_and_gives_the_same_run()
    {
        var original = new Scenario(ScenarioKinds.Race, "Test", TcpAlgorithm.Cubic, new TcpParams(Segments: 500, LossRate: 0.01, Seed: 77), new ArqParams(Seed: 5)).Normalized();
        var json = ScenarioFile.Serialize(original);
        Assert.Contains("\"format\": \"pwscenario\"", json);
        var opened = ScenarioFile.Parse(json);
        Assert.Null(opened.Error);
        // Lists (routing nodes, DNS queries) compare by reference, so compare the files they produce.
        Assert.Equal(ScenarioFile.Serialize(original), ScenarioFile.Serialize(opened.Scenario!));
        var a = TcpSimulator.Run(original.Tcp!, original.Algorithm);
        var b = TcpSimulator.Run(opened.Scenario!.Tcp!, opened.Scenario.Algorithm);
        Assert.Equal(a.Stats, b.Stats);
    }

    [Theory]
    [InlineData("not json", "lab.errors.notScenario")]
    [InlineData("{}", "lab.errors.notScenario")]
    [InlineData("""{"format":"other","version":1,"kind":"reno"}""", "lab.errors.notScenario")]
    [InlineData("""{"format":"pwscenario","version":99,"kind":"reno"}""", "lab.errors.newerVersion")]
    [InlineData("""{"format":"pwscenario","version":1,"kind":"nope"}""", "lab.errors.unknownKind")]
    [InlineData("[1,2]", "lab.errors.notScenario")]
    public void Bad_files_are_refused_with_a_reason(string json, string error)
    {
        var r = ScenarioFile.Parse(json);
        Assert.Null(r.Scenario);
        Assert.Equal(error, r.Error);
    }

    [Fact]
    public void Wild_values_in_a_file_are_clamped_and_the_seed_survives_javascript_numbers()
    {
        var r = ScenarioFile.Parse("""{"format":"pwscenario","version":1,"kind":"reno","tcp":{"segments":99999999,"lossRate":7,"seed":18446744073709551615}}""");
        Assert.Null(r.Error);
        Assert.Equal(5000, r.Scenario!.Tcp!.Segments);
        Assert.Equal(0.5, r.Scenario.Tcp.LossRate);
        Assert.True(r.Scenario.Tcp.Seed <= Prng.SafeSeedMask);
        Assert.NotNull(r.Scenario.Arq);
        Assert.Equal(ScenarioFile.MaxBytes, ScenarioFile.MaxBytes);
        Assert.Equal("lab.errors.tooBig", ScenarioFile.Parse(new string(' ', ScenarioFile.MaxBytes + 1)).Error);
    }

    [Fact]
    public void Presets_are_valid_and_behave_as_named()
    {
        Assert.Equal(["lossless", "highLatency", "congested"], ScenarioPresets.All.Select(p => p.Id).ToArray());
        var lossless = TcpSimulator.Run(ScenarioPresets.All[0].Tcp, TcpAlgorithm.Reno);
        Assert.Equal(0, lossless.Stats.Retransmissions);
        var congested = TcpSimulator.Run(ScenarioPresets.All[2].Tcp, TcpAlgorithm.Reno);
        Assert.True(congested.Stats.QueueDrops > 0);
        var slow = TcpSimulator.Run(ScenarioPresets.All[1].Tcp, TcpAlgorithm.Reno);
        var fast = TcpSimulator.Run(ScenarioPresets.All[0].Tcp, TcpAlgorithm.Reno);
        Assert.True(slow.Stats.DurationMs > fast.Stats.DurationMs * 2);
        Assert.All(ScenarioPresets.All, p => Assert.True(ArqSimulator.Run(p.Arq, ArqProtocol.SelectiveRepeat).Stats.Completed));
    }
}
