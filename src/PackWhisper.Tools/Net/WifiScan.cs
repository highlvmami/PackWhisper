using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PackWhisper.Tools.Net;

public sealed record WifiAccessPoint(string Ssid, string Bssid, int SignalPercent, int Channel, string Band, string? Radio, string? Security);

public sealed record ChannelLoad(int Channel, int Networks, int Overlapping, int StrongestSignal);

public sealed record WifiReport(IReadOnlyList<WifiAccessPoint> Networks, IReadOnlyList<ChannelLoad> Channels24, IReadOnlyList<ChannelLoad> Channels5, int? SuggestedChannel24, string? ConnectedSsid, string? Error);

/// <summary>
/// Item 3: nearby Wi-Fi networks, channel crowding and a channel suggestion. The list comes from the operating system's own scan
/// (<c>netsh wlan show networks mode=bssid</c> on Windows); no monitor mode and no packets are needed.
/// </summary>
public static class WifiScan
{
    // Labels differ by Windows language; the BSSID and the percent sign do not, so those two anchor the parser.
    private static readonly Regex SsidLine = new(@"^\s*SSID\s+\d+\s*:\s*(?<v>.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BssidLine = new(@"^\s*BSSID\s+\d+\s*:\s*(?<v>[0-9a-fA-F]{2}(?::[0-9a-fA-F]{2}){5})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Percent = new(@"^\s*[^:]+:\s*(?<v>\d{1,3})\s*%\s*$", RegexOptions.Compiled);
    private static readonly Regex Channel = new(@"^\s*(Channel|Kanal|Canal|Canale|Kanaal|Kanał)\s*:\s*(?<v>\d{1,3})\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Radio = new(@"^\s*(Radio type|Radyo türü|Funktyp|Tipo de radio|Type de radio)\s*:\s*(?<v>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Auth = new(@"^\s*(Authentication|Kimlik doğrulama|Authentifizierung|Autenticación|Authentification)\s*:\s*(?<v>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<WifiAccessPoint> Parse(string text)
    {
        var list = new List<WifiAccessPoint>();
        string ssid = "", security = "";
        string? bssid = null, radio = null;
        int signal = 0, channel = 0;

        void Flush()
        {
            if (bssid is not null && channel > 0)
                list.Add(new WifiAccessPoint(ssid.Length == 0 ? "(hidden)" : ssid, bssid.ToLowerInvariant(), Math.Clamp(signal, 0, 100), channel, BandOf(channel), radio, security.Length == 0 ? null : security));
            bssid = null; radio = null; signal = 0; channel = 0;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            Match m;
            if ((m = SsidLine.Match(line)).Success && !BssidLine.IsMatch(line)) { Flush(); ssid = m.Groups["v"].Value.Trim(); security = ""; }
            else if ((m = BssidLine.Match(line)).Success) { Flush(); bssid = m.Groups["v"].Value; }
            else if (bssid is not null && (m = Percent.Match(line)).Success) signal = int.Parse(m.Groups["v"].Value);
            else if (bssid is not null && (m = Channel.Match(line)).Success) channel = int.Parse(m.Groups["v"].Value);
            else if (bssid is not null && (m = Radio.Match(line)).Success) radio = m.Groups["v"].Value.Trim();
            else if ((m = Auth.Match(line)).Success && bssid is null) security = m.Groups["v"].Value.Trim();
        }

        Flush();
        return list;
    }

    public static string BandOf(int channel) => channel <= 14 ? "2.4" : "5";

    /// <summary>Per channel: how many networks use it and how many more overlap (2.4 GHz channels are 5 MHz apart but 20 MHz wide, so neighbours within 4 overlap).</summary>
    public static IReadOnlyList<ChannelLoad> Load(IEnumerable<WifiAccessPoint> aps, string band)
    {
        var list = aps.Where(a => a.Band == band).ToList();
        var channels = band == "2.4" ? Enumerable.Range(1, 13) : list.Select(a => a.Channel).Distinct().OrderBy(c => c);
        return channels.Select(c =>
        {
            var own = list.Where(a => a.Channel == c).ToList();
            var overlapping = band == "2.4" ? list.Count(a => a.Channel != c && Math.Abs(a.Channel - c) < 5) : 0;
            return new ChannelLoad(c, own.Count, overlapping, own.Count == 0 ? 0 : own.Max(a => a.SignalPercent));
        }).ToList();
    }

    /// <summary>Among the non-overlapping channels 1, 6 and 11, the one with the least traffic (weighted by signal strength).</summary>
    public static int? SuggestChannel24(IEnumerable<WifiAccessPoint> aps)
    {
        var list = aps.Where(a => a.Band == "2.4").ToList();
        if (list.Count == 0) return null;
        return new[] { 1, 6, 11 }.OrderBy(c => list.Where(a => Math.Abs(a.Channel - c) < 5).Sum(a => a.SignalPercent + (a.Channel == c ? 20 : 0))).First();
    }

    public static WifiReport Build(string netshOutput, string? connectedSsid)
    {
        var aps = Parse(netshOutput).OrderByDescending(a => a.SignalPercent).ToList();
        return new WifiReport(aps, Load(aps, "2.4"), Load(aps, "5"), SuggestChannel24(aps), connectedSsid, null);
    }

    /// <summary>Runs the system scan. Windows only; elsewhere (or without a Wi-Fi adapter) the report carries an error key.</summary>
    public static async Task<WifiReport> ScanAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return Failed("tools.wifi.errors.windowsOnly");
        try
        {
            var networks = await RunAsync("wlan show networks mode=bssid", ct);
            var current = await RunAsync("wlan show interfaces", ct);
            if (Parse(networks).Count == 0) return Failed("tools.wifi.errors.none");
            string? ssid = null;
            foreach (var line in current.Split('\n'))
            {
                var m = SsidLine.Match(line.TrimEnd('\r'));
                if (!m.Success) { var s = Regex.Match(line, @"^\s*SSID\s*:\s*(?<v>.+)$", RegexOptions.IgnoreCase); if (s.Success) { ssid = s.Groups["v"].Value.Trim(); break; } }
            }
            return Build(networks, ssid);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return Failed("tools.wifi.errors.none"); }
    }

    private static WifiReport Failed(string key) => new([], [], [], null, null, key);

    private static async Task<string> RunAsync(string arguments, CancellationToken ct)
    {
        using var p = Process.Start(new ProcessStartInfo("netsh", arguments) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })
            ?? throw new InvalidOperationException("netsh");
        var text = await p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return text;
    }
}
