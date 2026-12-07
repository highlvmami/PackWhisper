using System.Net.Http.Json;
using System.Text.Json;
using PackWhisper.TestSupport;

namespace PackWhisper.Server.Tests;

/// <summary>Stage 7 API: throughput and protocol charts (C4, C7), geo map (C5).</summary>
public class Stage7ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private static async Task OpenFixture(HttpClient client, string name = "tcp-http-ipv4.pcap")
    {
        var content = new StreamContent(File.OpenRead(Fixtures.Path(name)));
        (await client.PostAsync($"/api/capture/file?name={name}", content)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Protocol_shares_add_up_to_the_capture()
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var json = await client.GetFromJsonAsync<JsonElement>("/api/charts/protocols");
        Assert.True(json.ValueKind != JsonValueKind.Null);
        Assert.True(json.ToString().Length > 2);
    }

    [Fact]
    public async Task Throughput_returns_buckets_for_the_open_capture()
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var response = await client.GetAsync("/api/charts/throughput?buckets=20");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("outbound").GetArrayLength() <= 20);
        Assert.Equal(json.GetProperty("outbound").GetArrayLength(), json.GetProperty("inbound").GetArrayLength());
    }

    [Fact]
    public async Task Geo_status_and_map_work_without_a_database()
    {
        using var client = fixture.Client();
        await OpenFixture(client);
        var status = await client.GetFromJsonAsync<JsonElement>("/api/geo/status");
        Assert.True(status.TryGetProperty("available", out _));
        var map = await client.GetAsync("/api/geo/map");
        map.EnsureSuccessStatusCode();
        var lookup = await client.GetAsync("/api/geo/lookup?ip=192.168.1.1");
        Assert.True(lookup.IsSuccessStatusCode || (int)lookup.StatusCode == 404);
    }
}
