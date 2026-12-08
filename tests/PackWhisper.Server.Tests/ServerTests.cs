using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PackWhisper.Core.Branding;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Security;
using PackWhisper.TestSupport;

namespace PackWhisper.Server.Tests;

/// <summary>Runs the real server on a random loopback port, the same way the desktop app does.</summary>
public sealed class ServerFixture : IAsyncLifetime
{
    public const string Token = "test-token-123";
    public PackWhisperServer Server { get; private set; } = null!;
    private DirectoryInfo _dir = null!;

    public async Task InitializeAsync()
    {
        _dir = Directory.CreateTempSubdirectory("pw-server");
        CopyContent(Path.Combine(AppContext.BaseDirectory, "content"), Path.Combine(_dir.FullName, "content"));
        Server = await PackWhisperServer.StartAsync(new ServerOptions
        {
            Paths = new AppPaths(_dir.FullName, isPortable: false),
            ContentRoot = _dir.FullName,
            InMemoryDatabase = true,
            AccessToken = Token,
        }, new Serilog.LoggerConfiguration().CreateLogger());
    }

    private static void CopyContent(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(from)) CopyContent(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    public HttpClient Client(bool authenticated = true)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true }) { BaseAddress = Server.BaseUri };
        if (authenticated) client.DefaultRequestHeaders.Add(AccessTokenMiddleware.HeaderName, Token);
        return client;
    }

    public async Task DisposeAsync()
    {
        await Server.DisposeAsync();
        _dir.Delete(recursive: true);
    }
}

public class ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Listens_on_loopback_only()
    {
        Assert.Equal("127.0.0.1", fixture.Server.BaseUri.Host);
        Assert.NotEqual(0, fixture.Server.BaseUri.Port);
    }

    [Fact]
    public async Task Requests_without_the_token_are_rejected()
    {
        using var client = fixture.Client(authenticated: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/app")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Wrong_token_is_rejected()
    {
        using var client = fixture.Client(authenticated: false);
        client.DefaultRequestHeaders.Add(AccessTokenMiddleware.HeaderName, "guess");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/app")).StatusCode);
    }

    [Fact]
    public async Task Launch_url_sets_an_http_only_cookie_and_strips_the_token()
    {
        using var client = fixture.Client(authenticated: false);

        var launch = await client.GetAsync(fixture.Server.LaunchUri);
        Assert.Equal(HttpStatusCode.Redirect, launch.StatusCode);
        Assert.Equal("/", launch.Headers.Location!.OriginalString);
        var cookie = launch.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        // The cookie container now carries the session cookie.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/app")).StatusCode);
    }

    [Fact]
    public async Task Foreign_host_header_is_rejected_against_dns_rebinding()
    {
        using var client = fixture.Client();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/app");
        request.Headers.Host = "evil.example";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Cross_site_origin_is_rejected()
    {
        using var client = fixture.Client();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/app");
        request.Headers.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task App_info_reports_branding()
    {
        using var client = fixture.Client();
        var info = await client.GetFromJsonAsync<JsonElement>("/api/app");
        Assert.Equal("PackWhisper", info.GetProperty("name").GetString());
        Assert.False(info.GetProperty("isDesktop").GetBoolean());
    }

    [Fact]
    public async Task Uploaded_pcap_produces_connections_and_events()
    {
        using var client = fixture.Client();
        var content = new StreamContent(File.OpenRead(Fixtures.Path("tcp-http-ipv4.pcap")));
        (await client.PostAsync("/api/capture/file?name=tcp-http-ipv4.pcap", content)).EnsureSuccessStatusCode();

        var connections = await client.GetFromJsonAsync<JsonElement[]>("/api/connections");
        var tcp = Assert.Single(connections!, c => c.GetProperty("transport").GetString() == "tcp");
        Assert.Equal("example.test", tcp.GetProperty("domain").GetString());
        Assert.Contains("http", tcp.GetProperty("protocols").EnumerateArray().Select(p => p.GetString()));

        var http = await client.GetFromJsonAsync<JsonElement[]>("/api/events?kind=HttpRequest");
        var request = Assert.Single(http!);
        Assert.Equal("GET", request.GetProperty("details").GetProperty("message").GetProperty("method").GetString());

        var detail = await client.GetFromJsonAsync<JsonElement>("/api/connections/" + Uri.EscapeDataString(tcp.GetProperty("key").GetString()!));
        Assert.True(detail.GetProperty("tcp").GetProperty("handshakeComplete").GetBoolean());

        var rows = await client.GetFromJsonAsync<JsonElement[]>("/api/packets?from=1&count=100");
        Assert.Contains(rows!, r => r.GetProperty("info").GetString()!.Contains("[ACK] Seq=1 Ack=1"));
    }

    [Fact]
    public async Task Npcap_status_never_fails()
    {
        using var client = fixture.Client();
        var status = await client.GetFromJsonAsync<JsonElement>("/api/npcap");
        Assert.True(status.TryGetProperty("state", out _));
    }

    [Fact]
    public async Task Uploaded_pcap_is_parsed_and_packets_are_listed()
    {
        using var client = fixture.Client();
        var content = new StreamContent(File.OpenRead(Fixtures.Path("tcp-http-ipv4.pcap")));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        var response = await client.PostAsync("/api/capture/file?name=tcp-http-ipv4.pcap", content);
        response.EnsureSuccessStatusCode();
        var status = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("completed", status.GetProperty("state").GetString());
        Assert.Equal(10, status.GetProperty("packets").GetInt32());

        var rows = await client.GetFromJsonAsync<JsonElement[]>("/api/packets?from=1&count=100");
        Assert.Equal(10, rows!.Length);
        var flags = rows.Skip(1).Take(3).Select(r => string.Join(",", r.GetProperty("flags").EnumerateArray().Select(f => f.GetString())));
        Assert.Equal(["SYN", "SYN,ACK", "ACK"], flags);

        var detail = await client.GetFromJsonAsync<JsonElement>("/api/packets/2");
        Assert.Equal(3, detail.GetProperty("layers").GetArrayLength());
        Assert.False(string.IsNullOrEmpty(detail.GetProperty("bytesBase64").GetString()));
    }

    [Fact]
    public async Task Uploading_a_non_capture_file_returns_a_translatable_error()
    {
        using var client = fixture.Client();
        var response = await client.PostAsync("/api/capture/file?name=x.txt", new ByteArrayContent("hello world"u8.ToArray()));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("errors.file.unknownFormat", error.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Settings_round_trip_and_reset()
    {
        using var client = fixture.Client();
        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal("tr", settings.GetProperty("language").GetString());
        Assert.Equal("dark", settings.GetProperty("theme").GetString());

        var changed = JsonSerializer.Deserialize<Dictionary<string, object?>>(settings.GetRawText(), Json)!;
        changed["language"] = "en";
        changed["theme"] = "light";
        (await client.PutAsJsonAsync("/api/settings", changed)).EnsureSuccessStatusCode();

        var reloaded = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal("en", reloaded.GetProperty("language").GetString());
        Assert.Equal("light", reloaded.GetProperty("theme").GetString());

        (await client.PostAsync("/api/settings/reset", null)).EnsureSuccessStatusCode();
        Assert.Equal("tr", (await client.GetFromJsonAsync<JsonElement>("/api/settings")).GetProperty("language").GetString());
    }

    [Fact]
    public async Task Only_allow_listed_external_urls_can_be_opened()
    {
        using var client = fixture.Client();
        var bad = await client.PostAsJsonAsync("/api/system/open-external", new { url = "https://evil.example/" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var good = await client.PostAsJsonAsync("/api/system/open-external", new { url = "https://npcap.com/#download" });
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
    }

    [Fact]
    public async Task Plugins_list_contains_the_built_in_dissectors()
    {
        using var client = fixture.Client();
        var plugins = await client.GetFromJsonAsync<JsonElement[]>("/api/plugins");
        Assert.Contains(plugins!, p => p.GetProperty("id").GetString() == "builtin.tcp");
    }
}

public class AccessTokenTests
{
    [Fact]
    public void Generated_tokens_are_long_and_unique()
    {
        var a = new AccessToken();
        var b = new AccessToken();
        Assert.True(a.Value.Length >= 40);
        Assert.NotEqual(a.Value, b.Value);
        Assert.True(a.Matches(a.Value));
        Assert.False(a.Matches(b.Value));
        Assert.False(a.Matches(null));
    }

    [Fact]
    public void Loopback_endpoint_accepts_only_its_own_port()
    {
        var endpoint = new LoopbackEndpoint { Port = 5000 };
        Assert.True(endpoint.IsAllowedHost(new Microsoft.AspNetCore.Http.HostString("127.0.0.1", 5000)));
        Assert.True(endpoint.IsAllowedHost(new Microsoft.AspNetCore.Http.HostString("localhost", 5000)));
        Assert.False(endpoint.IsAllowedHost(new Microsoft.AspNetCore.Http.HostString("127.0.0.1", 5001)));
        Assert.False(endpoint.IsAllowedHost(new Microsoft.AspNetCore.Http.HostString("example.com", 5000)));
        Assert.True(endpoint.IsAllowedOrigin("http://127.0.0.1:5000"));
        Assert.False(endpoint.IsAllowedOrigin("https://example.com"));
    }
}
