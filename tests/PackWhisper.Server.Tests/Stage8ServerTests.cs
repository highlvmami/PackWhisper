using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using PackWhisper.TestSupport;

namespace PackWhisper.Server.Tests;

/// <summary>Stage 8 API: analyses (F, N), statistics (P7), expert info (P8) and follow stream (P6).</summary>
public class Stage8ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private static async Task OpenFixture(HttpClient client, string name = "tcp-http-ipv4.pcap")
    {
        var content = new StreamContent(File.OpenRead(Fixtures.Path(name)));
        (await client.PostAsync($"/api/capture/file?name={name}", content)).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("/api/analysis/talk")]
    [InlineData("/api/analysis/apps")]
    [InlineData("/api/analysis/findings")]
    [InlineData("/api/analysis/dns")]
    [InlineData("/api/analysis/sites")]
    [InlineData("/api/analysis/quality")]
    [InlineData("/api/analysis/trackers")]
    [InlineData("/api/analysis/plaintext")]
    [InlineData("/api/analysis/summary")]
    [InlineData("/api/analysis/expert")]
    [InlineData("/api/analysis/story")]
    [InlineData("/api/analysis/timeline")]
    [InlineData("/api/analysis/latency")]
    [InlineData("/api/analysis/tcp")]
    [InlineData("/api/analysis/tls")]
    [InlineData("/api/analysis/dnsreport")]
    [InlineData("/api/analysis/stats/hierarchy")]
    [InlineData("/api/analysis/stats/conversations")]
    [InlineData("/api/analysis/stats/endpoints")]
    [InlineData("/api/analysis/stats/lengths")]
    [InlineData("/api/analysis/stats/dns")]
    [InlineData("/api/analysis/stats/http")]
    public async Task Every_analysis_answers_for_an_open_capture(string url)
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        Assert.NotEqual(JsonValueKind.Undefined, (await response.Content.ReadFromJsonAsync<JsonElement>()).ValueKind);
    }

    [Fact]
    public async Task Statistics_describe_the_fixture()
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var summary = await client.GetFromJsonAsync<JsonElement>("/api/analysis/summary?label=x");
        Assert.True(summary.GetProperty("packets").GetInt32() > 0);
        Assert.Equal("x", summary.GetProperty("label").GetString());

        var hierarchy = await client.GetFromJsonAsync<JsonElement>("/api/analysis/stats/hierarchy");
        Assert.True(hierarchy.GetArrayLength() > 0);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/analysis/stats/unknown")).StatusCode);

        var plaintext = await client.GetFromJsonAsync<JsonElement>("/api/analysis/plaintext");
        Assert.True(plaintext.GetArrayLength() > 0);
        Assert.Equal("http", plaintext[0].GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Findings_accept_thresholds_within_limits()
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var result = await client.GetFromJsonAsync<JsonElement>("/api/analysis/findings?scanPorts=1&failed=1");
        Assert.Equal(3, result.GetProperty("thresholds").GetProperty("portScanPorts").GetInt32()); // clamped to the minimum
        Assert.Equal(2, result.GetProperty("thresholds").GetProperty("failedConnections").GetInt32());
    }

    [Fact]
    public async Task Follow_stream_returns_the_payload_for_the_screen()
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var connections = await client.GetFromJsonAsync<JsonElement>("/api/connections");
        var key = connections.EnumerateArray().First(c => c.GetProperty("transport").GetString() == "tcp").GetProperty("key").GetString()!;
        var stream = await client.GetFromJsonAsync<JsonElement>($"/api/analysis/stream?connection={Uri.EscapeDataString(key)}");
        var chunks = stream.GetProperty("chunks");
        Assert.True(chunks.GetArrayLength() > 0);
        var text = string.Concat(chunks.EnumerateArray().Select(c => Encoding.ASCII.GetString(Convert.FromBase64String(c.GetProperty("data").GetString()!))));
        Assert.Contains("HTTP/1.", text);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/analysis/stream?connection=tcp:none")).StatusCode);
    }

    [Fact]
    public async Task Compare_needs_two_summaries_and_shows_the_difference()
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var a = await client.GetFromJsonAsync<JsonElement>("/api/analysis/summary?label=a");
        var response = await client.PostAsJsonAsync("/api/analysis/compare", new { a, b = a });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.All(result.GetProperty("domains").EnumerateArray(), r => Assert.Equal("same", r.GetProperty("change").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/analysis/compare", new { a })).StatusCode);
    }

    [Fact]
    public async Task Analyses_are_empty_without_a_session_instead_of_failing()
    {
        using var client = fixture.Client();
        foreach (var url in new[] { "/api/analysis/talk", "/api/analysis/dns", "/api/analysis/expert", "/api/analysis/stats/conversations", "/api/analysis/story", "/api/analysis/timeline", "/api/analysis/latency", "/api/analysis/tcp", "/api/analysis/tls", "/api/analysis/dnsreport" })
            (await client.GetAsync(url)).EnsureSuccessStatusCode();
    }
}
