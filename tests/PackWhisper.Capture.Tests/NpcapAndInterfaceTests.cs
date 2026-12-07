using PackWhisper.Capture.Live;
using PackWhisper.Capture.Npcap;

namespace PackWhisper.Capture.Tests;

public class NpcapStatusEvaluatorTests
{
    private static readonly Version Min = new(1, 70);

    private static NpcapStatus Evaluate(Version? registry, string? library, bool adminOnly = false, bool elevated = false, bool windows = true) =>
        NpcapStatusEvaluator.Evaluate(new NpcapProbe(windows, registry, adminOnly, elevated, library, library is null ? "dll missing" : null), Min);

    [Fact]
    public void Nothing_installed() =>
        Assert.Equal(NpcapState.NotInstalled, Evaluate(null, null).State);

    [Fact]
    public void Ready_when_installed_and_loadable()
    {
        var status = Evaluate(new Version(1, 79), "Npcap version 1.79, based on libpcap version 1.10.4");
        Assert.Equal(NpcapState.Ready, status.State);
        Assert.True(status.CanCapture);
    }

    [Fact]
    public void Too_old() =>
        Assert.Equal(NpcapState.VersionTooOld, Evaluate(new Version(1, 10), "Npcap version 1.10").State);

    [Fact]
    public void Admin_only_without_elevation_requires_restart() =>
        Assert.Equal(NpcapState.AdminRequired, Evaluate(new Version(1, 79), "Npcap version 1.79", adminOnly: true).State);

    [Fact]
    public void Admin_only_when_elevated_is_fine() =>
        Assert.Equal(NpcapState.Ready, Evaluate(new Version(1, 79), "Npcap version 1.79", adminOnly: true, elevated: true).State);

    [Fact]
    public void Registry_says_installed_but_dll_fails() =>
        Assert.Equal(NpcapState.LoadFailed, Evaluate(new Version(1, 79), null).State);

    [Fact]
    public void Version_is_parsed_from_the_library_text_when_the_registry_has_none()
    {
        var status = Evaluate(null, "Npcap version 1.80, based on libpcap version 1.10.5");
        Assert.Equal(new Version(1, 80), status.InstalledVersion);
        Assert.Equal(NpcapState.Ready, status.State);
    }

    [Fact]
    public void Libpcap_on_linux_counts_as_ready() =>
        Assert.Equal(NpcapState.Ready, Evaluate(null, "libpcap version 1.10.4", windows: false).State);

    [Theory]
    [InlineData("Npcap version 1.79, based on libpcap version 1.10.4", true)]
    [InlineData("libpcap version 1.10.4 (with TPACKET_V3)", true)]
    [InlineData("Pcap version can't be identified. It is likely that pcap is not installed but you could be using a very old version.", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Recognises_a_missing_library_message(string? text, bool loaded) =>
        Assert.Equal(loaded, NpcapStatusEvaluator.LooksLoaded(text));

    [Theory]
    [InlineData("Npcap version 1.79, based on libpcap version 1.10.4", "1.79")]
    [InlineData("Npcap version 1.80", "1.80")]
    [InlineData("libpcap version 1.10.4", null)]
    [InlineData(null, null)]
    public void Parses_library_version(string? text, string? expected) =>
        Assert.Equal(expected is null ? null : Version.Parse(expected), NpcapStatusEvaluator.ParseLibraryVersion(text));
}

public class InterfaceRankingTests
{
    private static CaptureInterfaceInfo Nic(string id, InterfaceKind kind, bool up = true, bool gateway = false, long rx = 0,
        string name = "nic", string description = "") =>
        new(id, name, description, kind, up ? ["192.0.2.5"] : [], null, up, gateway, false, rx, 0);

    [Fact]
    public void Interface_with_internet_gateway_is_the_default()
    {
        var ranked = InterfaceRanking.Rank([
            Nic("lo", InterfaceKind.Loopback),
            Nic("eth", InterfaceKind.Ethernet, up: false),
            Nic("wifi", InterfaceKind.WiFi, gateway: true, rx: 10),
            Nic("vm", InterfaceKind.Virtual, gateway: false, rx: 999),
        ]);

        Assert.Equal("wifi", ranked[0].Id);
        Assert.True(ranked[0].IsDefault);
        Assert.Single(ranked, i => i.IsDefault);
        Assert.Equal("lo", ranked[^1].Kind == InterfaceKind.Loopback ? ranked[^1].Id : ranked[^2].Id);
    }

    [Fact]
    public void Previously_used_interface_wins_when_it_still_has_internet()
    {
        var ranked = InterfaceRanking.Rank([
            Nic("wifi", InterfaceKind.WiFi, gateway: true, rx: 1000),
            Nic("eth", InterfaceKind.Ethernet, gateway: true, rx: 5),
        ], preferredId: "eth");

        Assert.Equal("eth", ranked[0].Id);
    }

    [Fact]
    public void Loopback_is_never_the_default()
    {
        var ranked = InterfaceRanking.Rank([Nic("lo", InterfaceKind.Loopback, gateway: true)]);
        Assert.False(ranked[0].IsDefault);
    }

    [Theory]
    [InlineData("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", true)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6 AX201 160MHz", false)]
    [InlineData("Ethernet 2", "TAP-Windows Adapter V9", true)]
    public void Detects_virtual_adapters(string name, string description, bool expected) =>
        Assert.Equal(expected, InterfaceRanking.LooksVirtual(name, description));
}
