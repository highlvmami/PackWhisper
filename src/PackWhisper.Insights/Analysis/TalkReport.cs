using PackWhisper.Core.Tracking;

namespace PackWhisper.Insights.Analysis;

public sealed record RemoteSummary(string Host, string? Country, int Connections, long BytesSent, long BytesReceived);

public sealed record AppTalk(string App, int Connections, long BytesSent, long BytesReceived, IReadOnlyList<RemoteSummary> Remotes, IReadOnlyList<string> Countries);

public sealed record AppUsage(string App, int Connections, long BytesSent, long BytesReceived, double FirstSeen, double LastSeen);

/// <summary>F1 "Who is my computer talking to?" and F2 "Which applications use the most data?".</summary>
public static class TalkReport
{
    /// <summary>Applications → remote hosts, countries, bytes and connection counts (F1).</summary>
    public static IReadOnlyList<AppTalk> WhoTalks(AnalysisInput input, int maxRemotesPerApp = 50)
    {
        return input.Connections
            .Where(c => c.Transport is "tcp" or "udp")
            .GroupBy(AnalysisInput.AppName)
            .Select(g =>
            {
                var remotes = g.GroupBy(c => AnalysisInput.BaseDomain(input.Host(c)))
                    .Select(h => new RemoteSummary(
                        h.Key,
                        input.CountryOf(AnalysisInput.RemoteAddress(h.First())),
                        h.Count(),
                        h.Sum(AnalysisInput.BytesSent),
                        h.Sum(AnalysisInput.BytesReceived)))
                    .OrderByDescending(r => r.BytesSent + r.BytesReceived)
                    .ToList();
                var countries = remotes.Select(r => r.Country).Where(c => c is not null).Cast<string>().Distinct().Order().ToArray();
                return new AppTalk(g.Key, g.Count(), g.Sum(AnalysisInput.BytesSent), g.Sum(AnalysisInput.BytesReceived), remotes.Take(maxRemotesPerApp).ToArray(), countries);
            })
            .OrderByDescending(a => a.BytesSent + a.BytesReceived)
            .ToArray();
    }

    /// <summary>Applications ranked by data, optionally limited to a time range (Unix ms) (F2).</summary>
    public static IReadOnlyList<AppUsage> TopApps(AnalysisInput input, long? fromMs = null, long? toMs = null)
    {
        var inRange = input.Connections.Where(c => c.Transport is "tcp" or "udp").Where(c =>
            (fromMs is null || c.LastSeen.ToUnixTimeMilliseconds() >= fromMs) && (toMs is null || c.FirstSeen.ToUnixTimeMilliseconds() <= toMs));
        return inRange.GroupBy(AnalysisInput.AppName)
            .Select(g => new AppUsage(g.Key, g.Count(), g.Sum(AnalysisInput.BytesSent), g.Sum(AnalysisInput.BytesReceived),
                g.Min(c => c.FirstSeen).ToUnixTimeMilliseconds(), g.Max(c => c.LastSeen).ToUnixTimeMilliseconds()))
            .OrderByDescending(a => a.BytesSent + a.BytesReceived)
            .ToArray();
    }
}
