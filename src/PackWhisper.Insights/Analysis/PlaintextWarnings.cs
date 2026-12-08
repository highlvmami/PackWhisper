using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <summary>N4: something was sent without encryption.</summary>
/// <param name="Kind">http, ftp, telnet, pop3, imap, smtp.</param>
public sealed record PlaintextWarning(
    string Kind, string Host, string? Method, string? Target, bool IsForm, bool HasCredentialsHeader, string App,
    double Time, string? Connection, long Packet);

/// <summary>N4 — unencrypted traffic: plain HTTP (POST highlighted) and legacy protocols by port.</summary>
public static class PlaintextWarnings
{
    private static readonly Dictionary<int, string> LegacyPorts = new() { [21] = "ftp", [23] = "telnet", [110] = "pop3", [143] = "imap", [25] = "smtp" };

    public static IReadOnlyList<PlaintextWarning> Analyze(AnalysisInput input)
    {
        var apps = input.Connections.ToDictionary(c => c.Key, c => (App: AnalysisInput.AppName(c), Host: input.Host(c)));
        var warnings = new List<PlaintextWarning>();

        foreach (var e in input.Events)
        {
            if (e is not MessageEvent { Message: HttpMessage { IsRequest: true } http } m) continue;
            var key = m.Connection?.ToString();
            var info = key is not null && apps.TryGetValue(key, out var a) ? a : ("", "");
            var host = http.Header("Host") ?? info.Item2;
            // Only whether a credentials header exists is kept, never its value.
            var credentials = http.Header("Authorization") is not null;
            var isForm = string.Equals(http.Method, "POST", StringComparison.OrdinalIgnoreCase)
                         || (http.Header("Content-Type")?.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ?? false);
            warnings.Add(new PlaintextWarning("http", host, http.Method, http.Target, isForm, credentials, info.Item1,
                m.Timestamp.ToUnixTimeMilliseconds(), key, m.PacketNumbers.Count > 0 ? m.PacketNumbers[0] : 0));
        }

        foreach (var c in input.Connections.OfType<TcpConnection>().Where(SuspiciousTraffic.Established))
        {
            if (!LegacyPorts.TryGetValue(c.Server.Port, out var kind)) continue;
            warnings.Add(new PlaintextWarning(kind, input.Host(c), null, null, false, false, AnalysisInput.AppName(c),
                c.FirstSeen.ToUnixTimeMilliseconds(), c.Key, 0));
        }
        return warnings.OrderBy(w => w.Time).ToArray();
    }
}
