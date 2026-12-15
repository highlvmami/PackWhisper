using System.Net;
using PackWhisper.Insights.Analysis;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Api;

/// <summary>Trackers list (N3), loaded once; a trackers.json in the data folder replaces the built-in one.</summary>
public sealed class TrackerService(ServerOptions options)
{
    private readonly Lazy<TrackerList> _list = new(() => TrackerList.Load(Path.Combine(options.ContentRoot, "content"), options.Paths.DataDirectory));

    public TrackerList List => _list.Value;
}

/// <summary>Stage 8: analyses (F1-F5, N1-N5) and the statistics menu (P6-P8).</summary>
public static class AnalysisEndpoints
{
    public static void MapAnalysisApi(this RouteGroupBuilder api)
    {
        var a = api.MapGroup("/analysis");

        // F1: who is this computer talking to?
        a.MapGet("/talk", (SessionManager s, GeoService geo) => Results.Ok(TalkReport.WhoTalks(Input(s, geo))));

        // F2: applications by data, optionally for a time range (Unix ms).
        a.MapGet("/apps", (SessionManager s, GeoService geo, long? from, long? to) => Results.Ok(TalkReport.TopApps(Input(s, geo), from, to)));

        // F3: hints with adjustable thresholds.
        a.MapGet("/findings", (SessionManager s, GeoService geo, int? scanPorts, double? scanSeconds, int? failed, int? nameLength, double? entropy) =>
        {
            var d = SuspiciousThresholds.Default;
            var limits = new SuspiciousThresholds(
                Math.Clamp(scanPorts ?? d.PortScanPorts, 3, 1000), Math.Clamp(scanSeconds ?? d.PortScanWindowSeconds, 1, 600),
                Math.Clamp(failed ?? d.FailedConnections, 2, 1000), Math.Clamp(nameLength ?? d.LongNameLength, 20, 200),
                Math.Clamp(entropy ?? d.RandomNameEntropy, 2.5, 5));
            return Results.Ok(new { thresholds = limits, findings = SuspiciousTraffic.Analyze(Input(s, geo), limits) });
        });

        // F4
        a.MapGet("/dns", (SessionManager s, GeoService geo, string? search, string? app) => Results.Ok(DnsHistory.Build(Input(s, geo), search, app)));

        // F5
        a.MapGet("/sites", (SessionManager s, GeoService geo) => Results.Ok(Waterfall.Sites(Input(s, geo))));
        a.MapGet("/waterfall", (SessionManager s, GeoService geo, string site) =>
            Waterfall.Build(Input(s, geo), site) is { } w ? Results.Ok(w) : Results.NotFound(new ApiError("errors.notFound")));

        // N2
        a.MapGet("/quality", (SessionManager s, GeoService geo, string? connection) => Results.Ok(QualityScore.Calculate(Input(s, geo), connection)));

        // N3
        a.MapGet("/trackers", (SessionManager s, GeoService geo, TrackerService trackers) =>
            Results.Ok(new { list = new { trackers.List.Name, trackers.List.Version, trackers.List.Count }, apps = TrackerReport.Analyze(Input(s, geo), trackers.List) }));

        // Stage 16: story (12), timeline (13), latency (14), TCP diagnosis (15), TLS (16), DNS report (17).
        a.MapGet("/story", (SessionManager s, GeoService geo) => Results.Ok(Story.Build(Input(s, geo))));
        a.MapGet("/timeline", (SessionManager s, GeoService geo, int? buckets) => Results.Ok(Timeline.Build(Input(s, geo), buckets ?? 60)));
        a.MapGet("/latency", (SessionManager s, GeoService geo) => Results.Ok(AppLatency.Build(Input(s, geo))));
        a.MapGet("/tcp", (SessionManager s, GeoService geo) => Results.Ok(TcpDiagnosis.Build(Input(s, geo))));
        a.MapGet("/tls", (SessionManager s, GeoService geo) => Results.Ok(TlsReport.Build(Input(s, geo))));
        a.MapGet("/dnsreport", (SessionManager s, GeoService geo) => Results.Ok(DnsReport.Build(Input(s, geo))));

        // N4
        a.MapGet("/plaintext", (SessionManager s, GeoService geo) => Results.Ok(PlaintextWarnings.Analyze(Input(s, geo))));

        // N1: summary of the open capture, and a comparison of two summaries.
        a.MapGet("/summary", (SessionManager s, GeoService geo, string? label) => Results.Ok(CaptureSummary.From(Input(s, geo), label ?? "")));
        a.MapPost("/compare", (CompareRequest request) =>
            request.A is null || request.B is null ? Results.BadRequest(new ApiError("errors.badRequest")) : Results.Ok(CaptureComparison.Compare(request.A, request.B)));

        // P7
        a.MapGet("/stats/{kind}", (SessionManager s, GeoService geo, string kind) =>
        {
            var input = Input(s, geo);
            return kind switch
            {
                "hierarchy" => Results.Ok(Statistics.ProtocolHierarchy(input)),
                "conversations" => Results.Ok(Statistics.Conversations(input)),
                "endpoints" => Results.Ok(Statistics.Endpoints(input)),
                "lengths" => Results.Ok(Statistics.PacketLengths(input)),
                "dns" => Results.Ok(Statistics.Dns(input)),
                "http" => Results.Ok(Statistics.Http(input)),
                _ => Results.NotFound(new ApiError("errors.notFound")),
            };
        });

        // P8
        a.MapGet("/expert", (SessionManager s, GeoService geo, string? severity) => Results.Ok(ExpertInfo.Build(Input(s, geo), severity)));

        // Files in plain HTTP responses. The list carries no file contents; the user saves one with an explicit click.
        a.MapGet("/files", (SessionManager s, GeoService geo, TlsKeyLog keys) => Results.Ok(FileExtractor.Find(Input(s, geo), keys: keys.Count > 0 ? keys : null)));
        a.MapGet("/files/download", (SessionManager s, GeoService geo, TlsKeyLog keys, string connection, int index, HttpContext http) =>
        {
            if (FileExtractor.Get(Input(s, geo), connection, index, keys.Count > 0 ? keys : null) is not { Data: { } data } file) return Results.NotFound(new ApiError("errors.notFound"));
            // Never let the browser guess a type or run the file: always a download, always opaque bytes.
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(data, "application/octet-stream", FileExtractor.SafeName(file.Name, "download"));
        });

        // RTP streams (voice/video over UDP): statistics, and G.711 audio as WAV when the user saves it.
        a.MapGet("/voip", (SessionManager s, GeoService geo) => Results.Ok(RtpAnalysis.Streams(Input(s, geo))));
        a.MapGet("/voip/audio", (SessionManager s, GeoService geo, string id, HttpContext http) =>
        {
            if (RtpAnalysis.ToWav(Input(s, geo), id) is not { } wav) return Results.NotFound(new ApiError("errors.notFound"));
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(wav, "audio/wav", "call.wav");
        });

        // P6: payload goes to the screen only (H3); nothing is written anywhere.
        a.MapGet("/stream", (SessionManager s, GeoService geo, TlsKeyLog keys, string connection, bool? decrypt) =>
        {
            var input = Input(s, geo);
            var stream = decrypt == true ? TlsDecryptor.Decrypt(input, connection, keys) : null;
            stream ??= FollowStream.Build(input, connection);
            return stream is { } f ? Results.Ok(f) : Results.NotFound(new ApiError("errors.notFound"));
        });

        // TLS key log (SSLKEYLOGFILE format): kept in memory for this run only, never written to disk.
        a.MapGet("/tls/keys", (TlsKeyLog keys) => Results.Ok(new { secrets = keys.Count }));
        a.MapPost("/tls/keys", async (HttpContext http, TlsKeyLog keys) =>
        {
            var size = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (size is { IsReadOnly: false }) size.MaxRequestBodySize = 16 * 1024 * 1024;
            using var reader = new StreamReader(http.Request.Body);
            keys.Add(await reader.ReadToEndAsync());
            return Results.Ok(new { secrets = keys.Count });
        });
        a.MapDelete("/tls/keys", (TlsKeyLog keys) => { keys.Clear(); return Results.Ok(new { secrets = 0 }); });
    }

    public sealed record CompareRequest(CaptureSummary? A, CaptureSummary? B);

    private static AnalysisInput Input(SessionManager s, GeoService geo)
    {
        var session = s.Current;
        var tracker = session?.Tracker;
        var db = geo.Database;
        return new AnalysisInput
        {
            Connections = tracker?.Connections ?? [],
            Events = session?.Events.Snapshot() ?? [],
            Packets = session?.Packets.Snapshot() ?? [],
            CountryOf = ip => db?.Lookup(ip)?.CountryCode,
            NameOf = ip => tracker?.Names.Lookup(ip),
        };
    }
}
