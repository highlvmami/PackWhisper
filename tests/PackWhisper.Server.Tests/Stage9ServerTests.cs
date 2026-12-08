using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using PackWhisper.TestSupport;

namespace PackWhisper.Server.Tests;

/// <summary>Stage 9 API: laboratory simulations (D1-D7).</summary>
public class Stage9ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    [Fact]
    public async Task Presets_are_listed()
    {
        using var client = fixture.Client();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/sim/presets");
        Assert.True(json.GetArrayLength() >= 3);
    }

    [Fact]
    public async Task Tcp_run_returns_points_and_events()
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync("/api/sim/tcp/run", new { algorithm = "reno", @params = new { segments = 100, lossRate = 0.02, seed = 3 } });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("points").GetArrayLength() > 5);
        Assert.True(json.GetProperty("events").GetArrayLength() > 5);
        Assert.Equal("reno", json.GetProperty("algorithm").GetString());
    }

    [Fact]
    public async Task Race_gives_three_algorithms_without_events()
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync("/api/sim/tcp/race", new { @params = new { segments = 100, lossRate = 0.01 } });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, json.GetArrayLength());
        Assert.Equal(0, json[0].GetProperty("events").GetArrayLength());
    }

    [Fact]
    public async Task Arq_compare_gives_both_protocols()
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync("/api/sim/arq/compare", new { @params = new { segments = 8, windowSize = 4, lossRate = 0.2 } });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetArrayLength());
    }

    [Fact]
    public async Task Scenario_open_accepts_a_good_file_and_rejects_others()
    {
        using var client = fixture.Client();
        var good = PackWhisper.Simulation.ScenarioFile.Serialize(new PackWhisper.Simulation.Scenario("race", "x"));
        var ok = await client.PostAsync("/api/sim/scenario/open", new StringContent(good, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var bad = await client.PostAsync("/api/sim/scenario/open", new StringContent("{\"hello\":1}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("lab.errors.notScenario", await bad.Content.ReadAsStringAsync());
    }
}
