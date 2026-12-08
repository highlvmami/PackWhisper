using System.Text.Json;

namespace PackWhisper.Insights.Analysis;

public sealed record TrackerHit(string Domain, string Category, string Tracker);

/// <summary>
/// N3: ad and tracker domains. A host matches when it is a listed domain or a subdomain of one.
/// The list lives in <c>content/trackers/trackers.json</c> and can be replaced from the data folder (updatable).
/// </summary>
public sealed class TrackerList
{
    private readonly Dictionary<string, string> _domains;

    public TrackerList(IDictionary<string, string> domains) =>
        _domains = new Dictionary<string, string>(domains, StringComparer.OrdinalIgnoreCase);

    public static TrackerList Empty { get; } = new(new Dictionary<string, string>());

    public int Count => _domains.Count;
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";

    public static TrackerList Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var map = new Dictionary<string, string>();
        if (root.TryGetProperty("domains", out var domains))
            foreach (var p in domains.EnumerateObject()) map[p.Name.Trim().ToLowerInvariant()] = p.Value.GetString() ?? "other";
        return new TrackerList(map)
        {
            Name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
            Version = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "",
        };
    }

    /// <summary>Loads the user's list from <paramref name="dataRoot"/> when present, otherwise the built-in one from <paramref name="contentRoot"/>.</summary>
    public static TrackerList Load(string contentRoot, string? dataRoot = null)
    {
        foreach (var path in new[] { dataRoot is null ? null : Path.Combine(dataRoot, "trackers.json"), Path.Combine(contentRoot, "trackers", "trackers.json") })
        {
            if (path is null || !File.Exists(path)) continue;
            try { return Parse(File.ReadAllText(path)); }
            catch (JsonException) { /* a broken user list falls back to the next one */ }
        }
        return Empty;
    }

    public TrackerHit? Match(string host)
    {
        host = host.TrimEnd('.').ToLowerInvariant();
        var candidate = host;
        while (candidate.Contains('.'))
        {
            if (_domains.TryGetValue(candidate, out var category)) return new TrackerHit(host, category, candidate);
            candidate = candidate[(candidate.IndexOf('.') + 1)..];
        }
        return null;
    }
}

public sealed record TrackerApp(string App, int Trackers, int Connections, long Bytes, IReadOnlyDictionary<string, int> Categories, IReadOnlyList<TrackerHost> Hosts);
public sealed record TrackerHost(string Host, string Category, int Connections, long Bytes);

public static class TrackerReport
{
    /// <summary>Tracker domains contacted, per application, with categories (N3).</summary>
    public static IReadOnlyList<TrackerApp> Analyze(AnalysisInput input, TrackerList list)
    {
        var hits = new List<(string App, string Host, string Category, Core.Tracking.Connection C)>();
        foreach (var c in input.Connections.Where(c => c.Transport is "tcp" or "udp"))
        {
            var names = new[] { c.TlsServerName, c.Domain, input.NameOf(AnalysisInput.RemoteAddress(c)) }.Where(n => !string.IsNullOrEmpty(n)).Distinct();
            foreach (var name in names)
            {
                if (list.Match(name!) is { } hit) { hits.Add((AnalysisInput.AppName(c), name!, hit.Category, c)); break; }
            }
        }
        return hits.GroupBy(h => h.App).Select(g =>
        {
            var hosts = g.GroupBy(h => (h.Host, h.Category))
                .Select(x => new TrackerHost(x.Key.Host, x.Key.Category, x.Count(), x.Sum(h => h.C.BytesFromClient + h.C.BytesFromServer)))
                .OrderByDescending(h => h.Bytes).ToArray();
            return new TrackerApp(g.Key, hosts.Length, g.Count(), g.Sum(h => h.C.BytesFromClient + h.C.BytesFromServer),
                g.GroupBy(h => h.Category).ToDictionary(x => x.Key, x => x.Select(h => h.Host).Distinct().Count()), hosts);
        }).OrderByDescending(a => a.Trackers).ToArray();
    }
}
