using System.Globalization;
using PackWhisper.Capture.Files;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Settings;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Api;

/// <summary>Stage 6: field values for custom columns (P10), opening files by path, recent files and the start-up file (P16).</summary>
public static class WorkspaceEndpoints
{
    /// <summary>Only capture files can be opened by path.</summary>
    public static readonly string[] OpenableExtensions = [".pcap", ".pcapng", ".cap", ".pwsession"];

    public static void MapWorkspaceApi(this RouteGroupBuilder api)
    {
        // ?numbers=1,2,3&keys=ip.ttl,tcp.window_size → { "1": { "ip.ttl": "64" }, ... }
        api.MapGet("/packets/fields", (SessionManager s, string? numbers, string? keys) =>
        {
            var session = s.Current;
            var wanted = (keys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(20).ToArray();
            if (session is null || wanted.Length == 0) return Results.Ok(new Dictionary<string, Dictionary<string, string>>());
            var result = new Dictionary<string, Dictionary<string, string>>();
            foreach (var part in (numbers ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Take(500))
            {
                if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || session.Packets.Get(n) is not { } packet) continue;
                var values = new Dictionary<string, string>();
                var layers = session.Packets.LayersOf(packet);
                foreach (var key in wanted)
                {
                    if (FieldValue(layers, key) is { } value) values[key] = value;
                }

                result[n.ToString(CultureInfo.InvariantCulture)] = values;
            }

            return Results.Ok(result);
        });

        api.MapPost("/capture/open-path", async (OpenPathRequest request, SessionManager sessions, ISettingsStore settings, HttpContext http) =>
            await OpenPathAsync(request.Path, sessions, settings, http.RequestAborted));

        api.MapPost("/system/pick-file", async (ServerOptions options) =>
        {
            var path = await options.Shell.PickCaptureFileAsync();
            return path is null ? Results.NoContent() : Results.Ok(new { path });
        });

        // The file given on the command line, handed out once.
        api.MapPost("/startup-file", (ServerOptions options) =>
        {
            var path = options.StartupFile;
            options.StartupFile = null;
            return path is null ? Results.NoContent() : Results.Ok(new { path });
        });

        api.MapPost("/recent-files/clear", async (ISettingsStore store) =>
        {
            var current = await store.LoadAsync();
            var next = current with { RecentFiles = Array.Empty<RecentFile>() };
            await store.SaveAsync(next);
            return Results.Ok(next);
        });
    }

    internal static async Task<IResult> OpenPathAsync(string? path, SessionManager sessions, ISettingsStore settings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
            || !OpenableExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new ApiError("errors.file.notCapture"));
        }

        if (!File.Exists(path)) return Results.NotFound(new ApiError("errors.file.missing", Path.GetFileName(path)));

        var current = await settings.LoadAsync();
        await settings.SaveAsync(current.WithRecentFile(Path.GetFileName(path), path, DateTimeOffset.UtcNow));
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, useAsync: true);
            var session = await sessions.OpenFileAsync(stream, Path.GetFileName(path), stream.Length, ct,
                RingBufferLimits.FromMegabytes(current.RingBufferMegabytes, current.RingBufferPackets));
            return session.Error is CaptureFileException cfe
                ? Results.UnprocessableEntity(new ApiError(cfe.Code, cfe.Message))
                : Results.Ok(sessions.GetStatus());
        }
        catch (CaptureFileException ex)
        {
            return Results.UnprocessableEntity(new ApiError(ex.Code, ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new ApiError("errors.file.readFailed", ex.Message), statusCode: StatusCodes.Status409Conflict);
        }
    }

    /// <summary>Value of the first field with this key (depth-first through the layers), e.g. <c>ip.ttl</c>.</summary>
    public static string? FieldValue(IReadOnlyList<ProtocolLayer> layers, string key)
    {
        foreach (var layer in layers)
        {
            if (Find(layer.Fields, key) is { } value) return value;
        }

        return null;

        static string? Find(IReadOnlyList<ProtocolField> fields, string key)
        {
            foreach (var f in fields)
            {
                if (f.Key == key) return f.Value;
                if (f.Children is { Count: > 0 } children && Find(children, key) is { } nested) return nested;
            }

            return null;
        }
    }

    public sealed record OpenPathRequest(string? Path);
}
