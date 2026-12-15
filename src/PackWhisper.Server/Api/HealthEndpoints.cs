using System.Text.Json;
using PackWhisper.Core.Sessions;
using PackWhisper.Insights.Analysis;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;
using PackWhisper.Core.Sources;

namespace PackWhisper.Server.Api;

/// <summary>One finished live capture, reduced to a few numbers. No addresses, names or packet data are kept.</summary>
public sealed record HealthRecord(DateTimeOffset At, double DurationSeconds, long Packets, long Bytes, double? AvgRttMs, double? RetransmissionPercent, int? Quality);

/// <summary>
/// Network health history: when a live capture ends, its round-trip time, retransmission rate and quality score are
/// appended to a small file in the data folder. Nothing is collected while no capture is open, and the user can clear it.
/// </summary>
public sealed class HealthHistory
{
    public const int MaxRecords = 500;
    private readonly string _path;
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public HealthHistory(ServerOptions options, SessionManager sessions)
    {
        _path = Path.Combine(options.Paths.DataDirectory, "health-history.json");
        if (sessions is not null) sessions.LiveSessionEnded += OnEnded; // null only in unit tests
    }

    private void OnEnded(CaptureSession session)
    {
        try
        {
            var input = new AnalysisInput
            {
                Connections = session.Tracker?.Connections ?? [],
                Events = session.Events.Snapshot(),
                Packets = session.Packets.Snapshot(),
                CountryOf = _ => null,
                NameOf = _ => null,
            };
            var summary = CaptureSummary.From(input, "");
            Add(new HealthRecord(DateTimeOffset.UtcNow, summary.DurationSeconds, summary.Packets, summary.Bytes, summary.AvgRttMs, summary.RetransmissionPercent, summary.Quality));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // History is a convenience; a locked file must never disturb the capture.
        }
    }

    /// <summary>Very short captures say nothing about the network and are not recorded.</summary>
    public bool Add(HealthRecord record)
    {
        if (record.Packets < 50 || record.DurationSeconds < 10) return false;
        lock (_gate)
        {
            var all = Load().Append(record).TakeLast(MaxRecords).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(all, Json));
        }

        return true;
    }

    public IReadOnlyList<HealthRecord> Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return [];
            try { return JsonSerializer.Deserialize<List<HealthRecord>>(File.ReadAllText(_path), Json) ?? []; }
            catch (JsonException) { return []; }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
    }
}

public static class HealthEndpoints
{
    public static void MapHealthApi(this RouteGroupBuilder api)
    {
        api.MapGet("/health/history", (HealthHistory h) => Results.Ok(h.Load()));
        api.MapGet("/privacy/history", (PrivacyHistory h) => Results.Ok(h.Load()));
        api.MapDelete("/privacy/history", (PrivacyHistory h) => { h.Clear(); return Results.NoContent(); });
        api.MapDelete("/health/history", (HealthHistory h) => { h.Clear(); return Results.NoContent(); });
    }
}
