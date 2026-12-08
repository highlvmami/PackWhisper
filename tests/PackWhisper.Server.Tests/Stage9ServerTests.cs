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

/// <summary>Stage 10 API: laboratory II (K1-K6).</summary>
public class Stage10ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    [Theory]
    [InlineData("/api/sim/routing/run")]
    [InlineData("/api/sim/nat/run")]
    [InlineData("/api/sim/switch/run")]
    [InlineData("/api/sim/mac/run")]
    [InlineData("/api/sim/dns/run")]
    [InlineData("/api/sim/http/race")]
    public async Task Every_experiment_runs_with_default_parameters(string url)
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync(url, new { });
        response.EnsureSuccessStatusCode();
        Assert.NotEqual(JsonValueKind.Null, (await response.Content.ReadFromJsonAsync<JsonElement>()).ValueKind);
    }

    [Fact]
    public async Task Routing_accepts_a_drawn_network_and_reports_counting_to_infinity()
    {
        using var client = fixture.Client();
        var body = new
        {
            @params = new
            {
                nodes = new[] { new { id = "A", x = 0, y = 0 }, new { id = "B", x = 1, y = 0 }, new { id = "C", x = 2, y = 0 } },
                links = new[] { new { a = "A", b = "B", cost = 1 }, new { a = "B", b = "C", cost = 1 } },
                algorithm = "distanceVector", breakA = "B", breakB = "C",
            },
        };
        var json = await (await client.PostAsJsonAsync("/api/sim/routing/run", body)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(json.GetProperty("steps").EnumerateArray(), s => s.GetProperty("key").GetString() == "sim.route.dvCounting");
    }

    [Fact]
    public async Task Dns_takes_queries_and_http_gives_three_protocols()
    {
        using var client = fixture.Client();
        var dns = await (await client.PostAsJsonAsync("/api/sim/dns/run", new { @params = new { queries = new[] { new { atS = 0, name = "a.example.com" }, new { atS = 1, name = "a.example.com" } } } })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("hit", dns.GetProperty("steps")[1].GetProperty("kind").GetString());
        var http = await (await client.PostAsJsonAsync("/api/sim/http/race", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, http.GetArrayLength());
        Assert.Equal("http3", http[2].GetProperty("version").GetString());
    }
}

/// <summary>Stage 11 API: network tools (J1-J6). Only the parts that need no network are called for real.</summary>
public class Stage11ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    [Fact]
    public async Task Subnet_describes_and_divides()
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync("/api/tools/subnet", new { input = "192.168.0.0/24", newPrefix = 26 });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("255.255.255.0", json.GetProperty("subnet").GetProperty("netmask").GetString());
        Assert.Equal(4, json.GetProperty("split").GetProperty("parts").GetArrayLength());
    }

    [Fact]
    public async Task Subnet_rejects_garbage()
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync("/api/tools/subnet", new { input = "banana" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ping_refuses_a_multicast_target()
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync("/api/tools/ping", new { target = "224.0.0.1" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Lan_scan_without_consent_probes_nothing()
    {
        using var client = fixture.Client();
        var subnets = await client.GetFromJsonAsync<JsonElement>("/api/tools/lan/subnets");
        if (subnets.GetArrayLength() == 0) return; // the build machine may have no private network
        var response = await client.PostAsJsonAsync("/api/tools/lan/scan", new { consent = false });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("tools.lan.errors.consent", json.GetProperty("errorKey").GetString());
        Assert.Equal(0, json.GetProperty("probed").GetInt32());
    }

    [Fact]
    public async Task Dns_rejects_an_unknown_type()
    {
        using var client = fixture.Client();
        var json = await (await client.PostAsJsonAsync("/api/tools/dns", new { name = "example.com", type = "XYZ" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("error", json.GetProperty("result").GetString());
    }
}

/// <summary>Stage 12 API: lessons, quiz and glossary (E2-E4).</summary>
public class Stage12ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    // The default fixture has an empty content folder; the lesson content is copied next to the test binaries by the Server project.

    [Fact]
    public async Task Lessons_glossary_and_quiz_are_served()
    {
        using var client = fixture.Client();
        var lessons = await client.GetFromJsonAsync<JsonElement>("/api/learn/lessons");
        Assert.True(lessons.GetArrayLength() >= 11);
        Assert.False(string.IsNullOrEmpty(lessons[0].GetProperty("title").GetProperty("tr").GetString()));
        var terms = await client.GetFromJsonAsync<JsonElement>("/api/learn/glossary");
        Assert.True(terms.GetArrayLength() >= 30);
        var quiz = await client.GetFromJsonAsync<JsonElement>("/api/learn/quiz?count=8&seed=3&capture=false");
        Assert.Equal(8, quiz.GetArrayLength());
        var q = quiz[0];
        Assert.InRange(q.GetProperty("answer").GetInt32(), 0, q.GetProperty("options").GetArrayLength() - 1);
    }

    [Fact]
    public async Task Check_without_a_capture_is_not_done()
    {
        using var client = fixture.Client();
        var response = await client.PostAsJsonAsync("/api/learn/check", new { watch = new[] { "DnsQuery" } });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("done").GetBoolean());
    }

    [Fact]
    public async Task Quiz_topic_filter_is_applied()
    {
        using var client = fixture.Client();
        var quiz = await client.GetFromJsonAsync<JsonElement>("/api/learn/quiz?count=5&topic=dns&capture=false");
        Assert.True(quiz.GetArrayLength() > 0);
        foreach (var q in quiz.EnumerateArray()) Assert.Equal("dns", q.GetProperty("topic").GetString());
    }
}
