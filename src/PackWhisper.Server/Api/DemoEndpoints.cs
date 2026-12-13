using PackWhisper.Core.Settings;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Api;

/// <summary>Demo captures (I1): sample files that ship with the app so it can be tried without Npcap.</summary>
public static class DemoEndpoints
{
    public static IReadOnlyList<string> List(string contentRoot)
    {
        var dir = Path.Combine(contentRoot, "content", "demo-pcaps");
        if (!Directory.Exists(dir)) return Array.Empty<string>();
        return Directory.EnumerateFiles(dir)
            .Where(p => p.EndsWith(".pcap", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".pcapng", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetFileNameWithoutExtension(p)!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Full path of a demo by id; only names that exist in the folder are accepted (no path tricks).</summary>
    public static string? Resolve(string contentRoot, string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || !List(contentRoot).Contains(id)) return null;
        var dir = Path.Combine(contentRoot, "content", "demo-pcaps");
        return Directory.EnumerateFiles(dir).FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == id);
    }

    public static void MapDemoApi(this RouteGroupBuilder api)
    {
        api.MapGet("/demo", (ServerOptions options) => Results.Ok(List(options.ContentRoot)));
        api.MapPost("/demo/open", async (DemoOpenRequest request, ServerOptions options, SessionManager sessions, ISettingsStore settings, HttpContext http) =>
        {
            var path = Resolve(options.ContentRoot, request.Id);
            return path is null
                ? Results.NotFound(new ApiError("errors.file.missing", request.Id))
                : await WorkspaceEndpoints.OpenPathAsync(path, sessions, settings, http.RequestAborted);
        });
    }
}

public sealed record DemoOpenRequest(string? Id);
