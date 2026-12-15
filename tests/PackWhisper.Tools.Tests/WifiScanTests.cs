using PackWhisper.Tools.Net;

namespace PackWhisper.Tools.Tests;

public class WifiScanTests
{
    private const string English = """
        Interface name : Wi-Fi
        There are 2 networks currently visible.

        SSID 1 : Home
            Network type            : Infrastructure
            Authentication          : WPA2-Personal
            Encryption              : CCMP
            BSSID 1                 : aa:bb:cc:00:00:01
                 Signal             : 88%
                 Radio type         : 802.11n
                 Channel            : 6
        SSID 2 : Cafe
            Authentication          : Open
            BSSID 1                 : aa:bb:cc:00:00:02
                 Signal             : 40%
                 Radio type         : 802.11ac
                 Channel            : 36
            BSSID 2                 : aa:bb:cc:00:00:03
                 Signal             : 30%
                 Radio type         : 802.11n
                 Channel            : 7
        """;

    private const string Turkish = """
        SSID 1 : Ev
            Kimlik doğrulama        : WPA2-Personal
            BSSID 1                 : AA:BB:CC:00:00:09
                 Sinyal             : 72%
                 Radyo türü         : 802.11n
                 Kanal              : 11
        """;

    [Fact]
    public void Parses_every_access_point_of_every_network()
    {
        var aps = WifiScan.Parse(English);
        Assert.Equal(3, aps.Count);
        Assert.Equal(("Home", 88, 6, "2.4", "WPA2-Personal"), (aps[0].Ssid, aps[0].SignalPercent, aps[0].Channel, aps[0].Band, aps[0].Security));
        Assert.Equal("5", aps[1].Band);
        Assert.Equal("Cafe", aps[2].Ssid);
    }

    [Fact]
    public void Understands_a_Turkish_Windows()
    {
        var ap = Assert.Single(WifiScan.Parse(Turkish));
        Assert.Equal((72, 11, "aa:bb:cc:00:00:09"), (ap.SignalPercent, ap.Channel, ap.Bssid));
    }

    [Fact]
    public void Counts_overlap_between_neighbouring_2_4_GHz_channels()
    {
        var load = WifiScan.Load(WifiScan.Parse(English), "2.4");
        Assert.Equal(1, load.Single(c => c.Channel == 6).Networks);
        Assert.Equal(1, load.Single(c => c.Channel == 6).Overlapping);
        Assert.Equal(0, load.Single(c => c.Channel == 13).Networks);
    }

    [Fact]
    public void Suggests_the_quietest_of_1_6_and_11()
    {
        var report = WifiScan.Build(English, "Home");
        Assert.Equal(1, report.SuggestedChannel24);
        Assert.Equal("Home", report.ConnectedSsid);
        Assert.Null(WifiScan.SuggestChannel24([]));
    }
}
