using System.Text.Json;
using PackWhisper.Insights.Analysis;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Sources;

namespace PackWhisper.Server.Api;

/// <summary>One application's tracker contact in one capture: counts only, no domain names.</summary>
public sealed record PrivacyApp(string App, int Trackers, int Connections, IReadOnlyDictionary<string, int> Categories);

/// <summary>One finished live capture, reduced to tracker counts per application and counts of unencrypted exchanges.</summary>
public sealed record PrivacyRecord(DateTimeOffset At, double DurationSeconds, IReadOnlyList<PrivacyApp> Apps, IReadOnlyDictionary<string, int> Plaintext);

/// <summary>
/// Item 6: how many tracker domains each application contacted, capture after capture. Like the network health history it adds
/// one small record when a live capture ends, keeps no domain names or addresses, collects nothing while no capture is open,
/// and can be cleared.
/// </summary>
public sealed class PrivacyHistory
{
    public const int MaxRecords = 200;
    private readonly string _path;
    private readonly object _gate = new();
    private readonly TrackerService? _trackers;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public PrivacyHistory(ServerOptions options, SessionManager sessions, TrackerService trackers)
    {
        _path = Path.Combine(options.Paths.DataDirectory, "privacy-history.json");
        _trackers = trackers;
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
            var record = Summarize(input, _trackers!.List, DateTimeOffset.UtcNow);
            if (record is not null) Add(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A convenience only; it must never disturb the capture.
        }
    }

    /// <summary>Null for a capture too short to say anything.</summary>
    public static PrivacyRecord? Summarize(AnalysisInput input, TrackerList list, DateTimeOffset at)
    {
        if (input.Connections.Count == 0) return null;
        var first = input.Packets.Count > 0 ? input.Packets.Min(p => p.Timestamp) : at;
        var last = input.Packets.Count > 0 ? input.Packets.Max(p => p.Timestamp) : at;
        var apps = TrackerReport.Analyze(input, list).Select(a => new PrivacyApp(string.IsNullOrEmpty(a.App) ? "" : a.App, a.Trackers, a.Connections, a.Categories)).ToList();
        var plain = PlaintextWarnings.Analyze(input).GroupBy(w => w.Kind).ToDictionary(g => g.Key, g => g.Count());
        return new PrivacyRecord(at, Math.Round((last - first).TotalSeconds, 1), apps, plain);
    }

    public void Add(PrivacyRecord record)
    {
        lock (_gate)
        {
            var all = Load().Append(record).TakeLast(MaxRecords).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(all, Json));
        }
    }

    public IReadOnlyList<PrivacyRecord> Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return [];
            try { return JsonSerializer.Deserialize<List<PrivacyRecord>>(File.ReadAllText(_path), Json) ?? []; }
            catch (JsonException) { return []; }
        }
    }

    public void Clear()
    {
        lock (_gate) { if (File.Exists(_path)) File.Delete(_path); }
    }
}
