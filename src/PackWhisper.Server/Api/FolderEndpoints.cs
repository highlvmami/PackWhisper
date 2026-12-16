using PackWhisper.Capture.Files;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Tracking;
using PackWhisper.Dissectors;
using PackWhisper.Insights.Analysis;

namespace PackWhisper.Server.Api;

/// <summary>One capture file of a folder, with its metadata-only summary or the reason it could not be read.</summary>
public sealed record FolderFileSummary(string Name, long SizeBytes, CaptureSummary? Summary, string? Error);

public sealed record FolderSummaryResult(string Folder, IReadOnlyList<FolderFileSummary> Files, bool Truncated);

public sealed record FolderSummaryRequest(string? Path, bool Recursive = false);

/// <summary>
/// Summary table of a folder of capture files. Each file is analysed one after another and reduced to the
/// same numbers as a single-file summary; nothing is kept afterwards and the files are only read.
/// </summary>
public static class FolderEndpoints
{
    public const int MaxFiles = 200;
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());
    private static readonly string[] Extensions = [".pcap", ".pcapng", ".cap"];

    public static IReadOnlyList<string> Find(string folder, bool recursive, out bool truncated)
    {
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var all = Directory.EnumerateFiles(folder, "*", option)
            .Where(p => Extensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Take(MaxFiles + 1)
            .ToList();
        truncated = all.Count > MaxFiles;
        return all.Take(MaxFiles).ToList();
    }

    public static async Task<FolderFileSummary> SummarizeAsync(string path, string label, CancellationToken ct)
    {
        long size = 0;
        try
        {
            size = new FileInfo(path).Length;
            await using var session = new CaptureSession(FilePacketSource.Open(path), Pipeline,
                id => new NetEventEngine(id, new LocalAddressPolicy(), []), RingBufferLimits.Default);
            session.Start();
            await session.Completion.WaitAsync(ct);
            if (session.State == SessionState.Failed) return new FolderFileSummary(label, size, null, session.Error?.Message ?? "failed");
            var input = new AnalysisInput
            {
                Connections = session.Tracker?.Connections ?? [],
                Events = session.Events.Snapshot(),
                Packets = session.Packets.Snapshot(),
                CountryOf = _ => null,
                NameOf = ip => session.Tracker?.Names.Lookup(ip),
            };
            return new FolderFileSummary(label, size, CaptureSummary.From(input, label), null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new FolderFileSummary(label, size, null, ex.Message);
        }
    }

    public static void MapFolderApi(this RouteGroupBuilder api)
    {
        api.MapPost("/folder/summary", async (FolderSummaryRequest request, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Path) || !Path.IsPathRooted(request.Path) || !Directory.Exists(request.Path))
                return Results.BadRequest(new ApiError("errors.folder.notFound"));
            var files = Find(request.Path, request.Recursive, out var truncated);
            var list = new List<FolderFileSummary>();
            foreach (var file in files)
                list.Add(await SummarizeAsync(file, Path.GetRelativePath(request.Path, file), ct));
            return Results.Ok(new FolderSummaryResult(request.Path, list, truncated));
        });
    }
}
