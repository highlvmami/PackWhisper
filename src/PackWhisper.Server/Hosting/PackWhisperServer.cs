using Microsoft.AspNetCore.Hosting;
using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.FileProviders;
using PackWhisper.Capture.Live;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Plugins;
using PackWhisper.Core.Settings;
using PackWhisper.Dissectors;
using PackWhisper.Server.Api;
using PackWhisper.Server.Hubs;
using PackWhisper.Server.Security;
using PackWhisper.Server.Sessions;
using PackWhisper.Server.Storage;
using Serilog;

namespace PackWhisper.Server.Hosting;

/// <summary>
/// Starts the local server: Kestrel on 127.0.0.1 with a random free port, REST API,
/// SignalR hub and the static web UI. The desktop window navigates to <see cref="LaunchUri"/>.
/// </summary>
public sealed class PackWhisperServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private PackWhisperServer(WebApplication app, Uri baseUri, AccessToken token)
    {
        _app = app;
        BaseUri = baseUri;
        Token = token.Value;
    }

    public Uri BaseUri { get; }

    /// <summary>Per-launch secret; also usable as the <c>X-PackWhisper-Token</c> header.</summary>
    public string Token { get; }

    /// <summary>First URL to open: exchanges the token for a session cookie.</summary>
    public Uri LaunchUri => new(BaseUri, $"/?{AccessTokenMiddleware.QueryName}={Uri.EscapeDataString(Token)}");

    public IServiceProvider Services => _app.Services;

    /// <summary>JSON settings shared by the REST API and the SignalR hub.</summary>
    public static void ConfigureJson(System.Text.Json.JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
        options.Converters.Add(new IpAddressJsonConverter());
    }

    public static async Task<PackWhisperServer> StartAsync(ServerOptions options, Serilog.ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var webRoot = Path.Combine(options.ContentRoot, "wwwroot");
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = options.ContentRoot,
            EnvironmentName = Environments.Production,
        });

        builder.Host.UseSerilog(logger ?? Log.Logger, dispose: false);

        // Section 2: loopback only — the server is unreachable from other machines.
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, options.Port));

        // REST and SignalR must serialize the same way: events carry IP addresses (ARP, DHCP ...).
        builder.Services.ConfigureHttpJsonOptions(json => ConfigureJson(json.SerializerOptions));
        builder.Services.AddSignalR().AddJsonProtocol(json => ConfigureJson(json.PayloadSerializerOptions));

        var token = new AccessToken(options.AccessToken);
        var settingsStore = options.InMemoryDatabase
            ? SqliteSettingsStore.OpenInMemory()
            : SqliteSettingsStore.OpenFile(EnsureDirectory(options.Paths).DatabasePath);
        var settings = await settingsStore.LoadAsync(cancellationToken);
        if (!settingsStore.HasSavedSettings()
            && PackWhisper.Deployment.InstallState.TryLoad(options.InstallDirectory ?? AppContext.BaseDirectory)?.Preferences is { } prefs)
        {
            // First start after setup: apply the language and update-check choice from the wizard.
            settings = (settings with { Language = prefs.Language, AutoUpdateCheck = prefs.AutoUpdateCheck }).Normalize();
            await settingsStore.SaveAsync(settings, cancellationToken);
        }

        var pluginLog = logger ?? Log.Logger;
        var catalog = PluginCatalog.Load(
            [typeof(BuiltInDissectors).Assembly],
            options.PluginDirectory ?? Path.Combine(AppContext.BaseDirectory, "plugins"),
            settings.DisabledPlugins.ToHashSet(),
            (source, ex) => pluginLog.Warning(ex, "Plugin {Source} could not be loaded", source));
        var pipeline = new DissectionPipeline(catalog.EnabledDissectors,
            (dissector, ex) => pluginLog.Warning(ex, "Dissector {Dissector} threw", dissector.Descriptor.Id));

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(token);
        builder.Services.AddSingleton(new LoopbackEndpoint());
        builder.Services.AddSingleton<ISettingsStore>(settingsStore);
        builder.Services.AddSingleton(catalog);
        builder.Services.AddSingleton(pipeline);
        builder.Services.AddSingleton<LiveCaptureService>();
        builder.Services.AddSingleton<SessionManager>();
        builder.Services.AddSingleton<Api.GeoService>();
        builder.Services.AddSingleton<PackWhisper.Insights.Analysis.TlsKeyLog>();
        builder.Services.AddSingleton<Api.ToolsService>();
        builder.Services.AddSingleton<Api.LearningService>();
        builder.Services.AddSingleton<Api.TrackerService>();
        builder.Services.AddSingleton<Api.HealthHistory>();
        builder.Services.AddSingleton<Api.PrivacyHistory>();
        builder.Services.AddSingleton(sp => options.UpdateServiceFactory?.Invoke(sp) ?? ActivatorUtilities.CreateInstance<Updates.UpdateService>(sp));
        builder.Services.AddHostedService<PacketBroadcaster>();

        var app = builder.Build();
        app.UseMiddleware<AccessTokenMiddleware>();
        app.Use(async (context, next) =>
        {
            // The UI never needs to be framed or sniffed; keep the surface small.
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.XFrameOptions = "DENY";
            context.Response.Headers.CacheControl = "no-store";
            await next();
        });

        if (Directory.Exists(webRoot) && File.Exists(Path.Combine(webRoot, "index.html")))
        {
            var files = new PhysicalFileProvider(webRoot);
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        }
        else
        {
            app.MapGet("/", () => Results.Content(MissingUiPage, "text/html; charset=utf-8"));
        }

        var brandingDir = Path.Combine(options.ContentRoot, "branding");
        if (Directory.Exists(brandingDir))
        {
            app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(brandingDir), RequestPath = "/branding" });
        }

        app.MapPackWhisperApi();
        app.MapHub<CaptureHub>(CaptureHub.Path);

        app.Services.GetRequiredService<Api.HealthHistory>(); // starts listening for finished live captures
        app.Services.GetRequiredService<Api.PrivacyHistory>();
        await app.StartAsync(cancellationToken);

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var baseUri = new Uri(address.Replace("[::]", "127.0.0.1"));
        app.Services.GetRequiredService<LoopbackEndpoint>().Port = baseUri.Port;
        (logger ?? Log.Logger).Information("Local server listening on {Address}", baseUri);
        return new PackWhisperServer(app, baseUri, token);
    }

    private static Core.Branding.AppPaths EnsureDirectory(Core.Branding.AppPaths paths)
    {
        paths.EnsureCreated();
        return paths;
    }

    private const string MissingUiPage = """
        <!doctype html><meta charset="utf-8"><title>PackWhisper</title>
        <body style="font-family:sans-serif;background:#111;color:#eee;padding:2rem">
        <h1>Arayüz derlenmemiş / UI not built</h1>
        <p><code>cd frontend &amp;&amp; npm ci &amp;&amp; npm run build</code></p>
        </body>
        """;

    public async ValueTask DisposeAsync()
    {
        // Resolve everything before the container is disposed.
        var sessions = _app.Services.GetRequiredService<SessionManager>();
        var settings = _app.Services.GetService<ISettingsStore>() as IDisposable;
        await sessions.DisposeAsync();
        await _app.StopAsync();
        await _app.DisposeAsync();
        settings?.Dispose();
    }
}
