using System.Net;
using PackWhisper.Tools.Net;
using Xunit;

namespace PackWhisper.Tools.Tests;

public class LanDiscoveryTests
{
    private sealed class Fake(Dictionary<string, string> macs) : IArpProber
    {
        public int Probes;
        public Task<string?> ProbeAsync(IPAddress a, CancellationToken ct)
        {
            Interlocked.Increment(ref Probes);
            return Task.FromResult(macs.TryGetValue(a.ToString(), out var m) ? m : null);
        }
    }

    private static readonly LanSubnet Own = LanDiscovery.Make("eth0", IPAddress.Parse("192.168.1.20"), 24);
    private static readonly OuiDatabase Oui = OuiDatabase.Parse(["B827EB\tRaspberry Pi Foundation", "001122\tTP-Link", "001122334\tSpecific Block"]);

    [Fact]
    public async Task RefusesWithoutConsent()
    {
        var f = new Fake([]);
        var r = await LanDiscovery.ScanAsync(f, Own, [Own], false, null, Oui, null, CancellationToken.None, 0);
        Assert.Equal("tools.lan.errors.consent", r.ErrorKey);
        Assert.Equal(0, f.Probes);
    }

    [Fact]
    public async Task RefusesForeignSubnet()
    {
        var f = new Fake([]);
        var foreign = LanDiscovery.Make("x", IPAddress.Parse("10.0.0.5"), 24);
        var r = await LanDiscovery.ScanAsync(f, foreign, [Own], true, null, Oui, null, CancellationToken.None, 0);
        Assert.Equal("tools.lan.errors.notOwn", r.ErrorKey);
        Assert.Equal(0, f.Probes);
    }

    [Fact]
    public async Task FindsDevicesAndNamesVendors()
    {
        var f = new Fake(new() { ["192.168.1.1"] = "00:11:22:AA:BB:CC", ["192.168.1.50"] = "B8:27:EB:01:02:03", ["192.168.1.60"] = "DA:11:22:33:44:55" });
        var r = await LanDiscovery.ScanAsync(f, Own, [Own], true, IPAddress.Parse("192.168.1.1"), Oui, ip => Task.FromResult<string?>(ip.ToString() == "192.168.1.50" ? "pi.lan" : null), CancellationToken.None, 0);
        Assert.Null(r.ErrorKey);
        Assert.Equal(253, f.Probes); // every host except the machine itself
        Assert.Equal(new[] { "192.168.1.1", "192.168.1.50", "192.168.1.60" }, r.Devices.Where(d => !d.IsSelf).Select(d => d.Address));
        Assert.Equal("router", r.Devices.First(d => d.Address == "192.168.1.1").Kind);
        Assert.Equal("Raspberry Pi Foundation", r.Devices.First(d => d.Address == "192.168.1.50").Vendor);
        Assert.Equal("pi.lan", r.Devices.First(d => d.Address == "192.168.1.50").HostName);
        Assert.Equal("randomized", r.Devices.First(d => d.Address == "192.168.1.60").Kind);
    }

    [Fact]
    public void LargeSubnetIsCutToSlash24()
    {
        var s = LanDiscovery.Make("e", IPAddress.Parse("10.4.5.6"), 8);
        Assert.Equal(24, s.Prefix);
        Assert.Equal("10.4.5.0", s.Network.ToString());
    }

    [Fact]
    public void OuiLongestPrefixAndNormalising()
    {
        Assert.Equal("Specific Block", Oui.Lookup("00-11-22-33-4A-BB"));
        Assert.Equal("TP-Link", Oui.Lookup("0011.22AA.BBCC"));
        Assert.Null(Oui.Lookup("nonsense"));
    }
}
