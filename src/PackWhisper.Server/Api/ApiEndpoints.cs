using Microsoft.AspNetCore.Http.Features;
using PackWhisper.Capture.Files;
using PackWhisper.Capture.Live;
using PackWhisper.Capture.Npcap;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Plugins;
using PackWhisper.Core.Settings;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Api;

/// <summary>REST API used by the web UI. All routes sit behind <see cref="Security.AccessTokenMiddleware"/>.</summary>
public static class ApiEndpoints
{
    /// <summary>External pages the UI may ask the desktop shell to open. Anything else is refused.</summary>
    private static readonly string[] AllowedExternalHosts = ["npcap.com", "github.com"];

    public static void MapPackWhisperApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/app", (ServerOptions options) => Results.Ok(new
        {
            name = AppInfo.ProductName,
            version = AppInfo.Version.ToString(3),
            displayVersion = AppInfo.DisplayVersion,
            publisher = AppInfo.Publisher,
            logo = AppInfo.LogoPath,
            isDesktop = options.Shell.IsDesktop,
            isPortable = options.Paths.IsPortable,
            languages = AppSettings.SupportedLanguages,
        }));

        // ---- Npcap / system (H2) ----
        api.MapGet("/npcap", () => Results.Ok(NpcapDetector.Detect()));

        api.MapPost("/system/restart-admin", async (ServerOptions options) =>
            await options.Shell.RestartAsAdministratorAsync()
                ? Results.Ok()
                : Results.Json(new ApiError("errors.system.restartFailed"), statusCode: StatusCodes.Status409Conflict));

        api.MapPost("/system/open-external", (OpenExternalRequest request, ServerOptions options) =>
        {
            if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !AllowedExternalHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new ApiError("errors.system.urlNotAllowed"));
            }

            options.Shell.OpenExternal(uri);
            return Results.Ok();
        });

        // ---- Interfaces & capture (A1, A2) ----
        api.MapGet("/interfaces", async (LiveCaptureService live, ISettingsStore settings) =>
        {
            try
            {
                var preferred = (await settings.LoadAsync()).LastInterfaceId;
                return Results.Ok(live.ListInterfaces(preferred));
            }
            catch (NpcapUnavailableException ex)
            {
                return NpcapError(ex.Status);
            }
        });

        api.MapPost("/capture/live", async (StartLiveRequest request, SessionManager sessions, ISettingsStore settings) =>
        {
            try
            {
                var current = await settings.LoadAsync();
                var filter = string.IsNullOrWhiteSpace(request.Filter) ? null : request.Filter.Trim();
                await sessions.StartLiveAsync(request.InterfaceId, filter, Limits(current));
                await settings.SaveAsync(current with { LastInterfaceId = request.InterfaceId, CaptureFilter = filter });
                return Results.Ok(sessions.GetStatus());
            }
            catch (NpcapUnavailableException ex)
            {
                return NpcapError(ex.Status);
            }
            catch (ArgumentException)
            {
                return Results.NotFound(new ApiError("errors.capture.interfaceNotFound"));
            }
            catch (SharpPcap.PcapException ex) when (!string.IsNullOrWhiteSpace(request.Filter) && ex.Message.Contains("filter", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new ApiError("errors.filter.invalid", ex.Message));
            }
            catch (SharpPcap.PcapException ex)
            {
                return Results.Json(new ApiError("errors.capture.openFailed", ex.Message), statusCode: StatusCodes.Status409Conflict);
            }
        });

        api.MapPost("/capture/pause", (SessionManager s) => { s.Pause(); return Results.Ok(s.GetStatus()); });
        api.MapPost("/capture/resume", (SessionManager s) => { s.Resume(); return Results.Ok(s.GetStatus()); });
        api.MapPost("/capture/stop", async (SessionManager s) => { await s.StopAsync(); return Results.Ok(s.GetStatus()); });

        // The file is streamed in the request body and parsed on the fly: nothing is written to disk.
        // Progress arrives over SignalR; aborting the request cancels the import.
        api.MapPost("/capture/file", async (HttpContext http, SessionManager sessions, ISettingsStore settings, string? name) =>
        {
            var sizeFeature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = null; // capture files can be large
            try
            {
                var loaded = await settings.LoadAsync();
                var limits = Limits(loaded);
                await settings.SaveAsync(loaded.WithRecentFile(SafeFileName(name), null, DateTimeOffset.UtcNow));
                var session = await sessions.OpenFileAsync(http.Request.Body, SafeFileName(name),
                    http.Request.ContentLength, http.RequestAborted, limits);
                var status = sessions.GetStatus();
                return session.Error is CaptureFileException cfe
                    ? Results.UnprocessableEntity(new ApiError(cfe.Code, cfe.Message))
                    : Results.Ok(status);
            }
            catch (OperationCanceledException)
            {
                return Results.StatusCode(499);
            }
            catch (CaptureFileException ex)
            {
                return Results.UnprocessableEntity(new ApiError(ex.Code, ex.Message));
            }
        });

        api.MapGet("/session", (SessionManager s) => Results.Ok(s.GetStatus()));

        api.MapGet("/packets", (SessionManager s, long? from, int? count) =>
        {
            var session = s.Current;
            if (session is null) return Results.Ok(Array.Empty<PacketRowDto>());
            var rows = session.Packets.GetRange(from ?? 1, Math.Clamp(count ?? 500, 1, 5000)).Select(PacketRowDto.From);
            return Results.Ok(rows);
        });

        api.MapGet("/packets/{number:long}", (SessionManager s, long number) =>
            s.Current?.Packets.Get(number) is { } packet
                ? Results.Ok(PacketDetailDto.From(packet, s.Current!.Packets.LayersOf(packet)))
                : Results.NotFound(new ApiError("errors.packet.notFound")));

        // ---- Settings (O4) & plugins (O1) ----
        api.MapTrackingApi();
        api.MapCaptureToolsApi();
        api.MapWorkspaceApi();
        api.MapChartsApi();
        api.MapAnalysisApi();
        api.MapSimulationApi();
        api.MapToolsApi();
        api.MapHealthApi();
        api.MapProfilesApi();
        api.MapDemoApi();
        api.MapFolderApi();
        api.MapLearnApi();

        api.MapGet("/settings", async (ISettingsStore store) => Results.Ok(await store.LoadAsync()));
        api.MapPut("/settings", async (AppSettings settings, ISettingsStore store, SessionManager sessions) =>
        {
            var normalized = settings.Normalize();
            await store.SaveAsync(normalized);
            sessions.Current?.Packets.SetLimits(Limits(normalized)); // A6: applies to the running session too
            return Results.Ok(normalized);
        });
        api.MapPost("/settings/reset", async (ISettingsStore store) => Results.Ok(await store.ResetAsync()));
        api.MapGet("/settings/profiles", async (ISettingsStore store) => Results.Ok(new
        {
            active = await store.GetActiveProfileAsync(),
            profiles = await store.ListProfilesAsync(),
        }));

        api.MapGet("/plugins", (PluginCatalog catalog) => Results.Ok(catalog.Entries));

        // ---- Updates (O3) ----
        api.MapGet("/update", async (Updates.UpdateService u) => Results.Ok(await u.GetStatusAsync()));
        api.MapPost("/update/check", async (Updates.UpdateService u) => Results.Ok(await u.CheckAsync(automatic: false)));
        api.MapPost("/update/skip", async (Updates.UpdateService u) => { await u.SkipAsync(); return Results.Ok(await u.GetStatusAsync()); });
        api.MapPost("/update/install", (Updates.UpdateService u) =>
        {
            // Long-running: progress is pushed over SignalR ("update").
            _ = Task.Run(() => u.InstallAsync());
            return Results.Accepted();
        });
        api.MapPost("/update/acknowledge", async (Updates.UpdateService u) => { u.AcknowledgeWhatsNew(); return Results.Ok(await u.GetStatusAsync()); });
    }

    private static IResult NpcapError(NpcapStatus status) =>
        Results.Json(new { code = "errors.npcap." + status.State.ToString().ToLowerInvariant(), npcap = status },
            statusCode: StatusCodes.Status409Conflict);

    internal static PackWhisper.Core.Sessions.RingBufferLimits Limits(AppSettings settings) =>
        PackWhisper.Core.Sessions.RingBufferLimits.FromMegabytes(settings.RingBufferMegabytes, settings.RingBufferPackets);

    private static string SafeFileName(string? name)
    {
        var fileName = Path.GetFileName(name ?? "capture");
        return string.IsNullOrWhiteSpace(fileName) ? "capture" : fileName;
    }

    public sealed record OpenExternalRequest(string Url);
}
