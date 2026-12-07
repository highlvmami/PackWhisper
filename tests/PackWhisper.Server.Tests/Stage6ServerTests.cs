using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PackWhisper.TestSupport;

namespace PackWhisper.Server.Tests;

/// <summary>Stage 6 API: field columns (P10), opening by path and recent files (P16).</summary>
public class Stage6ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private static async Task OpenFixture(HttpClient client, string name = "tcp-http-ipv4.pcap")
    {
        var content = new StreamContent(File.OpenRead(Fixtures.Path(name)));
        (await client.PostAsync($"/api/capture/file?name={name}", content)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Field_columns_return_values_by_packet_and_key()
    {
        using var client = fixture.Client();
        await OpenFixture(client);

        var result = await client.GetFromJsonAsync<Dictionary<string, Dictionary<string, string>>>("/api/packets/fields?numbers=1,2,9999&keys=ip.ttl,no.such.field");
        Assert.True(result!.ContainsKey("1"));
        Assert.True(result["1"].ContainsKey("ip.ttl"));
        Assert.False(result["1"].ContainsKey("no.such.field"));
        Assert.False(result.ContainsKey("9999"));

        var none = await client.GetFromJsonAsync<Dictionary<string, Dictionary<string, string>>>("/api/packets/fields?numbers=1");
        Assert.Empty(none!);
    }

    [Fact]
    public async Task Open_by_path_checks_extension_and_existence_and_records_recent_files()
    {
        using var client = fixture.Client();
        var path = Fixtures.Path("tcp-http-ipv4.pcap");

        var wrong = await client.PostAsJsonAsync("/api/capture/open-path", new { path = Path.Combine(Path.GetDirectoryName(path)!, "notes.txt") });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/capture/open-path", new { path = "relative.pcap" })).StatusCode);
        var missing = await client.PostAsJsonAsync("/api/capture/open-path", new { path = Path.Combine(Path.GetDirectoryName(path)!, "gone.pcap") });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var ok = await client.PostAsJsonAsync("/api/capture/open-path", new { path });
        ok.EnsureSuccessStatusCode();
        Assert.True((await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("packets").GetInt32() > 0);

        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal("tcp-http-ipv4.pcap", settings.GetProperty("recentFiles")[0].GetProperty("name").GetString());

        var cleared = await client.PostAsync("/api/recent-files/clear", null);
        cleared.EnsureSuccessStatusCode();
        Assert.Equal(0, (await cleared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recentFiles").GetArrayLength());
    }

    [Fact]
    public async Task Startup_file_and_native_picker_are_empty_without_a_desktop_shell()
    {
        using var client = fixture.Client();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/startup-file", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/system/pick-file", null)).StatusCode);
    }
}
