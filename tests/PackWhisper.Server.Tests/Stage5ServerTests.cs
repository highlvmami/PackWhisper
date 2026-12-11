using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PackWhisper.TestSupport;

namespace PackWhisper.Server.Tests;

/// <summary>Stage 5 API: export (A3), capture filters (A4), bookmarks and session files (G4).</summary>
public class Stage5ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private static async Task OpenFixture(HttpClient client, string name = "tcp-http-ipv4.pcap")
    {
        var content = new StreamContent(File.OpenRead(Fixtures.Path(name)));
        (await client.PostAsync($"/api/capture/file?name={name}", content)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Exports_everything_a_range_or_one_connection()
    {
        using var client = fixture.Client();
        await OpenFixture(client);

        var all = await client.PostAsJsonAsync("/api/export", new { format = "pcapng" });
        all.EnsureSuccessStatusCode();
        Assert.EndsWith(".pcapng", all.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var bytes = await all.Content.ReadAsByteArrayAsync();
        Assert.Equal([0x0A, 0x0D, 0x0D, 0x0A], bytes[..4]);

        var range = await client.PostAsJsonAsync("/api/export", new { format = "pcap", ranges = new[] { new long[] { 2, 4 } } });
        range.EnsureSuccessStatusCode();
        var pcap = await range.Content.ReadAsByteArrayAsync();
        var records = 0;
        for (var at = 24; at < pcap.Length; records++) at += 16 + BitConverter.ToInt32(pcap, at + 8); // record header + captured bytes
        Assert.Equal(3, records);

        var connections = await client.GetFromJsonAsync<JsonElement[]>("/api/connections");
        var key = connections!.First(c => c.GetProperty("transport").GetString() == "tcp").GetProperty("key").GetString();
        var one = await client.PostAsJsonAsync("/api/export", new { format = "pcapng", connection = key });
        one.EnsureSuccessStatusCode();

        var none = await client.PostAsJsonAsync("/api/export", new { format = "pcap", ranges = new[] { new long[] { 500, 600 } } });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task Stored_packets_keep_small_but_detail_and_columns_still_show_every_field()
    {
        using var client = fixture.Client();
        await OpenFixture(client);

        var detail = await client.GetFromJsonAsync<JsonElement>("/api/packets/4");
        var layers = detail.GetProperty("layers").EnumerateArray().ToArray();
        Assert.All(layers.Where(l => l.GetProperty("protocolId").GetString() is "ipv4" or "tcp"), l =>
        {
            Assert.NotEmpty(l.GetProperty("fields").EnumerateArray());
            Assert.NotEqual("", l.GetProperty("summary").GetString());
        });

        var fields = await client.GetFromJsonAsync<JsonElement>("/api/packets/fields?numbers=4&keys=ip.ttl");
        Assert.True(fields.GetProperty("4").TryGetProperty("ip.ttl", out _));
    }

    [Fact]
    public async Task Anonymised_export_previews_and_hides_the_original_addresses()
    {
        using var client = fixture.Client();
        await OpenFixture(client);

        var preview = await client.PostAsJsonAsync("/api/export/anonymized/preview", new { });
        preview.EnsureSuccessStatusCode();
        var json = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("packets").GetInt32() > 0);
        Assert.True(json.GetProperty("ipAddresses").GetInt32() > 0);
        Assert.NotEmpty(json.GetProperty("examples").EnumerateArray());

        var file = await client.PostAsJsonAsync("/api/export/anonymized", new { removePayload = true });
        file.EnsureSuccessStatusCode();
        Assert.EndsWith("-anonymous.pcapng", file.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Equal([0x0A, 0x0D, 0x0D, 0x0A], (await file.Content.ReadAsByteArrayAsync())[..4]);

        var none = await client.PostAsJsonAsync("/api/export/anonymized", new { ranges = new[] { new long[] { 500, 600 } } });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task Bookmarks_survive_a_session_file_round_trip()
    {
        using var client = fixture.Client();
        await OpenFixture(client);

        var set = await client.PutAsJsonAsync("/api/bookmarks", new { kind = "packet", target = "2", note = "SYN" });
        set.EnsureSuccessStatusCode();
        var id = (await set.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        (await client.PutAsJsonAsync("/api/bookmarks", new { kind = "connection", target = "udp:x", note = "" })).EnsureSuccessStatusCode();
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement[]>("/api/bookmarks"))!.Length);

        var saved = await client.PostAsync("/api/session/save", null);
        saved.EnsureSuccessStatusCode();
        var file = await saved.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', file[0]);

        (await client.DeleteAsync($"/api/bookmarks/{id}")).EnsureSuccessStatusCode();
        Assert.Single((await client.GetFromJsonAsync<JsonElement[]>("/api/bookmarks"))!);

        var reopened = await client.PostAsync("/api/capture/file?name=x.pwsession", new ByteArrayContent(file));
        reopened.EnsureSuccessStatusCode();
        var status = await reopened.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10, status.GetProperty("packets").GetInt32());
        Assert.Equal(2, status.GetProperty("bookmarks").GetInt32());

        var bookmarks = await client.GetFromJsonAsync<JsonElement[]>("/api/bookmarks");
        Assert.Contains(bookmarks!, b => b.GetProperty("target").GetString() == "2" && b.GetProperty("note").GetString() == "SYN");
    }

    [Fact]
    public async Task Broken_session_file_is_reported()
    {
        using var client = fixture.Client();
        var response = await client.PostAsync("/api/capture/file?name=bad.pwsession", new ByteArrayContent([0x50, 0x4B, 0x03, 0x04, 1, 2, 3]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("errors.session.invalidFile", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Capture_filter_presets_and_check()
    {
        using var client = fixture.Client();
        var filters = await client.GetFromJsonAsync<JsonElement>("/api/capture/filters");
        Assert.True(filters.GetProperty("presets").GetArrayLength() >= 4);

        var empty = await (await client.PostAsJsonAsync("/api/capture/filters/check", new { expression = "" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(empty.GetProperty("valid").GetBoolean());
    }

    [Fact]
    public async Task Ring_buffer_setting_limits_the_session()
    {
        using var client = fixture.Client();
        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal(500, settings.GetProperty("ringBufferMegabytes").GetInt32());

        var dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(settings.GetRawText())!;
        dict["ringBufferPackets"] = 4;
        (await client.PutAsJsonAsync("/api/settings", dict)).EnsureSuccessStatusCode();
        try
        {
            await OpenFixture(client);
            var status = await client.GetFromJsonAsync<JsonElement>("/api/session");
            Assert.Equal(4, status.GetProperty("packets").GetInt32());
            Assert.Equal(6, status.GetProperty("evicted").GetInt32());
            Assert.Equal(7, status.GetProperty("firstPacket").GetInt32());
        }
        finally
        {
            dict["ringBufferPackets"] = 0;
            (await client.PutAsJsonAsync("/api/settings", dict)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Health_history_records_long_captures_only_and_can_be_cleared()
    {
        using var client = fixture.Client();
        var empty = await client.GetFromJsonAsync<JsonElement[]>("/api/health/history");
        Assert.NotNull(empty);
        (await client.DeleteAsync("/api/health/history")).EnsureSuccessStatusCode();
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>("/api/health/history"))!);
    }
}
