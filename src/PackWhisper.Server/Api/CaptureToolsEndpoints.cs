using System.Collections.Concurrent;
using System.Globalization;
using PackWhisper.Capture.Files;
using PackWhisper.Capture.Live;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Settings;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Api;

/// <summary>Stage 5: capture filters (A4), applications (A5), export (A3), bookmarks and session files (G4).</summary>
public static class CaptureToolsEndpoints
{
    private static readonly ConcurrentDictionary<string, byte[]?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public static void MapCaptureToolsApi(this RouteGroupBuilder api)
    {
        // ---- A4: capture filter ----
        api.MapGet("/capture/filters", (SessionManager s) => Results.Ok(new
        {
            presets = CaptureFilters.Presets,
            appsSupported = s.Processes is not null,
        }));

        api.MapPost("/capture/filters/check", (CheckFilterRequest request) => Results.Ok(CaptureFilters.Check(request.Expression)));

        // "Only this application": BPF from the ports the app uses right now.
        api.MapPost("/capture/filters/app", (AppFilterRequest request, SessionManager s) =>
        {
            var app = s.Processes?.Applications().FirstOrDefault(a => string.Equals(a.Name, request.Name, StringComparison.OrdinalIgnoreCase));
            var expression = app is null ? null : CaptureFilters.ForApplication(app);
            return expression is null
                ? Results.NotFound(new ApiError("errors.filter.appNoPorts"))
                : Results.Ok(new { expression, tcpPorts = app!.TcpPorts.Count, udpPorts = app.UdpPorts.Count });
        });

        // ---- A5: applications ----
        api.MapGet("/apps", (SessionManager s) =>
            Results.Ok(s.Processes?.Applications().Select(a => new { a.Name, pids = a.ProcessIds, tcp = a.TcpPorts.Count, udp = a.UdpPorts.Count, ancestors = a.Ancestors })
                       .ToArray() ?? []));

        api.MapGet("/apps/{pid:int}/icon", (int pid, SessionManager s, ServerOptions options) =>
        {
            var path = s.Processes?.PathOf(pid);
            if (path is null) return Results.NotFound();
            var png = IconCache.GetOrAdd(path, p => options.Shell.GetFileIconPng(p));
            return png is null ? Results.NotFound() : Results.File(png, "image/png");
        });

        // ---- A3: export ----
        api.MapPost("/export", (ExportRequest request, SessionManager s) =>
        {
            var session = s.Current;
            if (session is null) return Results.NotFound(new ApiError("errors.export.nothing"));
            var format = request.Format.Equals("pcap", StringComparison.OrdinalIgnoreCase) ? ExportFormat.Pcap : ExportFormat.PcapNg;
            var packets = SelectPackets(session, request);
            if (packets.Count == 0) return Results.BadRequest(new ApiError("errors.export.nothing"));

            var notes = PacketNotes(session);
            var items = packets.Select(p => new ExportItem(p.Raw, notes.GetValueOrDefault(p.Number))).ToArray();
            if (format == ExportFormat.Pcap && !CaptureExporter.CanWritePcap(items.Select(i => i.Packet)))
            {
                return Results.BadRequest(new ApiError(CaptureExporter.MixedLinkTypes));
            }

            var buffer = new MemoryStream();
            CaptureExporter.Write(buffer, items, format, session.Source.DisplayName);
            buffer.Position = 0;
            var extension = format == ExportFormat.Pcap ? "pcap" : "pcapng";
            return Results.File(buffer, "application/vnd.tcpdump.pcap", $"{FileStem(session)}.{extension}");
        });

        // ---- M3: anonymised export (addresses replaced by pseudonyms, payload cleared) ----
        api.MapPost("/export/anonymized/preview", (AnonymizeRequest request, SessionManager s) =>
        {
            var session = s.Current;
            if (session is null) return Results.NotFound(new ApiError("errors.export.nothing"));
            var packets = SelectPackets(session, request.ToExportRequest());
            if (packets.Count == 0) return Results.BadRequest(new ApiError("errors.export.nothing"));
            var (_, report, examples) = PacketAnonymizer.Run(packets.Select(p => p.Raw), request.ToOptions());
            return Results.Ok(new
            {
                report.Packets,
                report.Skipped,
                report.IpAddresses,
                report.MacAddresses,
                report.DnsNames,
                examples = examples.Select(e => new { kind = e.Kind, from = e.From, to = e.To }).ToArray(),
            });
        });

        api.MapPost("/export/anonymized", (AnonymizeRequest request, SessionManager s) =>
        {
            var session = s.Current;
            if (session is null) return Results.NotFound(new ApiError("errors.export.nothing"));
            var packets = SelectPackets(session, request.ToExportRequest());
            if (packets.Count == 0) return Results.BadRequest(new ApiError("errors.export.nothing"));
            var (items, _, _) = PacketAnonymizer.Run(packets.Select(p => p.Raw), request.ToOptions());
            if (items.Count == 0) return Results.BadRequest(new ApiError("errors.export.nothing"));
            var buffer = new MemoryStream();
            CaptureExporter.Write(buffer, items.ToArray(), ExportFormat.PcapNg);
            buffer.Position = 0;
            return Results.File(buffer, "application/vnd.tcpdump.pcap", $"{FileStem(session)}-anonymous.pcapng");
        });

        // ---- G4: bookmarks and notes ----
        api.MapGet("/bookmarks", (SessionManager s) =>
            Results.Ok(s.Current?.Bookmarks.List().Select(BookmarkDto.From).ToArray() ?? []));

        api.MapPut("/bookmarks", (SetBookmarkRequest request, SessionManager s) =>
        {
            var session = s.Current;
            if (session is null) return Results.NotFound(new ApiError("errors.notFound"));
            var kind = request.Kind == "connection" ? BookmarkTarget.Connection : BookmarkTarget.Packet;
            if (string.IsNullOrWhiteSpace(request.Target)) return Results.BadRequest(new ApiError("errors.notFound"));
            var bookmark = session.Bookmarks.Set(kind, request.Target.Trim(), request.Note);
            return Results.Ok(BookmarkDto.From(bookmark));
        });

        api.MapDelete("/bookmarks/{id:guid}", (Guid id, SessionManager s) =>
            s.Current?.Bookmarks.Remove(id) == true ? Results.NoContent() : Results.NotFound(new ApiError("errors.notFound")));

        // .pwsession: packets + bookmarks + notes in one file.
        api.MapPost("/session/save", (SessionManager s) =>
        {
            var session = s.Current;
            if (session is null || session.Packets.Count == 0) return Results.BadRequest(new ApiError("errors.export.nothing"));
            var buffer = new MemoryStream();
            SessionFile.Write(buffer, session.Packets.Snapshot(), session.Bookmarks.List(), session.Source.DisplayName,
                session.Source.Kind.ToString().ToLowerInvariant(),
                (session.Source as LivePacketSource)?.Filter ?? (session.SessionFile as SessionFileInfo)?.CaptureFilter,
                session.Packets.Evicted);
            buffer.Position = 0;
            return Results.File(buffer, "application/zip", $"{FileStem(session)}.pwsession");
        });
    }

    internal static IReadOnlyList<PacketInfo> SelectPackets(CaptureSession session, ExportRequest request)
    {
        IEnumerable<PacketInfo> packets = session.Packets.Snapshot();
        if (request.Ranges is { Count: > 0 } ranges)
        {
            var sorted = ranges.Where(r => r.Length == 2 && r[0] <= r[1]).Select(r => (From: r[0], To: r[1])).OrderBy(r => r.From).ToArray();
            packets = packets.Where(p => InRanges(sorted, p.Number));
        }

        if (!string.IsNullOrEmpty(request.Connection))
        {
            packets = packets.Where(p => p.Analysis.ConnectionKey == request.Connection);
        }

        return packets.ToArray();
    }

    private static bool InRanges((long From, long To)[] ranges, long n)
    {
        // Binary search on the start of the ranges.
        int lo = 0, hi = ranges.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (ranges[mid].From > n) hi = mid - 1;
            else if (ranges[mid].To < n) lo = mid + 1;
            else return true;
        }

        // Overlapping ranges: fall back to a scan around the miss.
        return ranges.Any(r => r.From <= n && n <= r.To);
    }

    private static Dictionary<long, string> PacketNotes(CaptureSession session) =>
        session.Bookmarks.List()
            .Where(b => b.Kind == BookmarkTarget.Packet && b.Note.Length > 0)
            .Select(b => (Ok: long.TryParse(b.Target, NumberStyles.None, CultureInfo.InvariantCulture, out var n), N: n, b.Note))
            .Where(x => x.Ok)
            .GroupBy(x => x.N)
            .ToDictionary(g => g.Key, g => g.First().Note);

    private static string FileStem(CaptureSession session)
    {
        var name = Path.GetFileNameWithoutExtension(session.Source.DisplayName);
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
        if (string.IsNullOrEmpty(safe)) safe = "capture";
        return $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss}";
    }
}
