using System.Net.NetworkInformation;
using System.Net.Sockets;
using PackWhisper.Capture.Npcap;
using SharpPcap.LibPcap;

namespace PackWhisper.Capture.Live;

/// <summary>Lists capture interfaces and creates live packet sources (A1).</summary>
public sealed class LiveCaptureService
{
    /// <summary>
    /// Returns the interfaces Npcap can capture on, ranked best-first.
    /// Throws <see cref="NpcapUnavailableException"/> when Npcap is not usable.
    /// </summary>
    public IReadOnlyList<CaptureInterfaceInfo> ListInterfaces(string? preferredId = null)
    {
        var status = NpcapDetector.Detect();
        if (!status.CanCapture) throw new NpcapUnavailableException(status);

        IReadOnlyList<PcapInterface> pcapInterfaces;
        try
        {
            pcapInterfaces = PcapInterface.GetAllPcapInterfaces();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new NpcapUnavailableException(status with { State = NpcapState.LoadFailed, Detail = ex.Message });
        }

        var system = SafeGetSystemInterfaces();
        return InterfaceRanking.Rank(pcapInterfaces.Select(p => Describe(p, Match(p, system))), preferredId);
    }

    /// <summary>Creates a live source for the interface id returned by <see cref="ListInterfaces"/>.</summary>
    public LivePacketSource CreateSource(string interfaceId, LiveCaptureOptions? options = null)
    {
        var status = NpcapDetector.Detect();
        if (!status.CanCapture) throw new NpcapUnavailableException(status);

        var device = LibPcapLiveDeviceList.New().FirstOrDefault(d => d.Name == interfaceId)
            ?? throw new ArgumentException($"Interface '{interfaceId}' not found.", nameof(interfaceId));
        var pcap = device.Interface ?? throw new ArgumentException($"Interface '{interfaceId}' has no details.", nameof(interfaceId));
        var info = Describe(pcap, Match(pcap, SafeGetSystemInterfaces()));
        return new LivePacketSource(device, info.FriendlyName, options ?? new LiveCaptureOptions());
    }

    private static NetworkInterface[] SafeGetSystemInterfaces()
    {
        try { return NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return []; }
    }

    /// <summary>
    /// Npcap names devices <c>\Device\NPF_{GUID}</c>, Windows' own API uses <c>{GUID}</c>;
    /// on Linux both use the plain name (eth0).
    /// </summary>
    private static NetworkInterface? Match(PcapInterface pcap, NetworkInterface[] system) =>
        system.FirstOrDefault(n => pcap.Name.EndsWith(n.Id, StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(pcap.Name, n.Name, StringComparison.Ordinal));

    private static CaptureInterfaceInfo Describe(PcapInterface pcap, NetworkInterface? nic)
    {
        var isLoopback = pcap.Name.Contains("Loopback", StringComparison.OrdinalIgnoreCase)
                         || nic?.NetworkInterfaceType == NetworkInterfaceType.Loopback
                         || pcap.Name == "lo";
        var friendly = pcap.FriendlyName ?? nic?.Name ?? pcap.Description ?? pcap.Name;
        if (isLoopback && string.IsNullOrEmpty(pcap.FriendlyName)) friendly = "Loopback";
        var description = pcap.Description ?? nic?.Description ?? string.Empty;

        var kind = isLoopback ? InterfaceKind.Loopback
            : InterfaceRanking.LooksVirtual(friendly, description) ? InterfaceKind.Virtual
            : nic?.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => InterfaceKind.WiFi,
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => InterfaceKind.Ethernet,
                _ => InterfaceKind.Other,
            };

        var addresses = pcap.Addresses
            .Select(a => a.Addr?.ipAddress)
            .Where(ip => ip is not null && ip.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
            .Select(ip => ip!.ToString())
            .Distinct()
            .ToArray();

        long? received = null, sent = null;
        bool hasGateway = pcap.GatewayAddresses?.Any(g => !g.Equals(System.Net.IPAddress.Any)) == true;
        if (nic is not null)
        {
            try
            {
                var stats = nic.GetIPStatistics();
                received = stats.BytesReceived;
                sent = stats.BytesSent;
                hasGateway |= nic.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any));
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { }
        }

        var mac = pcap.MacAddress?.ToString();
        var isUp = nic?.OperationalStatus == OperationalStatus.Up || (nic is null && addresses.Length > 0) || isLoopback;
        return new CaptureInterfaceInfo(pcap.Name, friendly, description, kind, addresses,
            string.IsNullOrEmpty(mac) ? null : mac, isUp, hasGateway, IsDefault: false, received, sent);
    }
}

public sealed class NpcapUnavailableException(NpcapStatus status)
    : InvalidOperationException($"Npcap is not usable: {status.State}")
{
    public NpcapStatus Status { get; } = status;
}
