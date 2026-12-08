using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace PackWhisper.Tools.Net;

/// <summary>Asks one local address for its MAC. Injectable so tests never touch the network.</summary>
public interface IArpProber
{
    Task<string?> ProbeAsync(IPAddress address, CancellationToken ct);
}

public sealed class SystemArpProber : IArpProber
{
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] mac, ref int macLen);

    public async Task<string?> ProbeAsync(IPAddress address, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
            return await Task.Run(() =>
            {
                var mac = new byte[6];
                var len = mac.Length;
                var ip = BitConverter.ToUInt32(address.GetAddressBytes(), 0);
                return SendARP(ip, 0, mac, ref len) == 0 && len == 6 ? string.Join(":", mac.Select(b => b.ToString("X2"))) : null;
            }, ct);
        // Elsewhere (development and CI): ping to fill the neighbour table, then read it.
        try { using var p = new Ping(); await p.SendPingAsync(address, 300); } catch { }
        try
        {
            foreach (var l in File.ReadLines("/proc/net/arp").Skip(1))
            {
                var c = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (c.Length >= 4 && c[0] == address.ToString() && c[3] != "00:00:00:00:00:00") return c[3].ToUpperInvariant();
            }
        }
        catch { }
        return null;
    }
}

public sealed record LanSubnet(string Interface, IPAddress Address, int Prefix, IPAddress Network);
public sealed record LanDevice(string Address, string Mac, string? Vendor, string? HostName, string Kind, bool IsGateway, bool IsSelf);
public sealed record LanScan(string Subnet, int Probed, IReadOnlyList<LanDevice> Devices, string? ErrorKey);

/// <summary>
/// J4: finds the devices on the user's own network. Safety rules, enforced here and not only in the UI:
/// the caller must pass explicit consent; only the machine's own private IPv4 subnet is scanned; a subnet
/// larger than /22 is cut down to the /24 around the machine's address; probes are rate limited.
/// </summary>
public static class LanDiscovery
{
    public const int MinPrefix = 22, FallbackPrefix = 24, Parallel = 16, LaunchDelayMs = 5;

    public static IReadOnlyList<LanSubnet> OwnSubnets()
    {
        var list = new List<LanSubnet>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask is null) continue;
                if (IpInfo.Classify(ua.Address) != "private") continue;
                var prefix = SubnetCalculator.TryMaskToPrefix(ua.IPv4Mask.ToString(), out var p) ? p : FallbackPrefix;
                list.Add(Make(nic.Name, ua.Address, prefix));
            }
        }
        return list;
    }

    public static LanSubnet Make(string name, IPAddress address, int prefix)
    {
        if (prefix < MinPrefix) prefix = FallbackPrefix;
        return new LanSubnet(name, address, prefix, Network(address, prefix));
    }

    private static IPAddress Network(IPAddress a, int prefix)
    {
        var v = ToUInt(a) & (prefix == 0 ? 0 : uint.MaxValue << (32 - prefix));
        return FromUInt(v);
    }

    private static uint ToUInt(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
    private static IPAddress FromUInt(uint v) => new(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });

    public static async Task<LanScan> ScanAsync(IArpProber prober, LanSubnet subnet, IReadOnlyCollection<LanSubnet> own, bool consent,
        IPAddress? gateway, OuiDatabase? oui, Func<IPAddress, Task<string?>>? reverse, CancellationToken ct, int launchDelayMs = LaunchDelayMs)
    {
        var label = $"{subnet.Network}/{subnet.Prefix}";
        if (!consent) return new LanScan(label, 0, [], "tools.lan.errors.consent");
        if (!own.Any(o => o.Prefix == subnet.Prefix && o.Network.Equals(subnet.Network)) || subnet.Prefix < MinPrefix || IpInfo.Classify(subnet.Network) != "private")
            return new LanScan(label, 0, [], "tools.lan.errors.notOwn");

        var start = ToUInt(subnet.Network);
        var count = 1u << (32 - subnet.Prefix);
        var found = new List<LanDevice>();
        var gate = new SemaphoreSlim(Parallel);
        var tasks = new List<Task>();
        var probed = 0;
        try
        {
            for (uint i = 1; i + 1 < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var ip = FromUInt(start + i);
                await gate.WaitAsync(ct);
                probed++;
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        var isSelf = ip.Equals(subnet.Address);
                        var mac = isSelf ? OwnMac(subnet) : await prober.ProbeAsync(ip, ct);
                        if (mac == null) return;
                        var vendor = oui?.Lookup(mac);
                        var name = reverse == null ? null : await reverse(ip);
                        var isGate = gateway != null && ip.Equals(gateway);
                        var dev = new LanDevice(ip.ToString(), mac, vendor, name, GuessKind(vendor, mac, isGate), isGate, isSelf);
                        lock (found) found.Add(dev);
                    }
                    catch (OperationCanceledException) { }
                    finally { gate.Release(); }
                }, ct));
                if (launchDelayMs > 0) await Task.Delay(launchDelayMs, ct);
            }
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) { }
        found.Sort((a, b) => ToUInt(IPAddress.Parse(a.Address)).CompareTo(ToUInt(IPAddress.Parse(b.Address))));
        return new LanScan(label, probed, found, null);
    }

    private static string? OwnMac(LanSubnet s)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == s.Interface);
        var bytes = nic?.GetPhysicalAddress().GetAddressBytes();
        return bytes is { Length: 6 } ? string.Join(":", bytes.Select(b => b.ToString("X2"))) : "00:00:00:00:00:00";
    }

    /// <summary>A rough, honest guess from the vendor name. It is a hint for learning, never a fact.</summary>
    public static string GuessKind(string? vendor, string mac, bool isGateway)
    {
        if (isGateway) return "router";
        if (OuiDatabase.IsRandomized(mac)) return "randomized";
        if (vendor == null) return "unknown";
        var v = vendor.ToLowerInvariant();
        bool Has(params string[] k) => k.Any(v.Contains);
        if (Has("tp-link", "d-link", "netgear", "zyxel", "ubiquiti", "mikrotik", "tenda", "arcadyan", "sagemcom", "zte", "cisco", "huawei technologies", "technicolor")) return "network";
        if (Has("raspberry")) return "singleBoard";
        if (Has("espressif", "tuya", "shelly", "sonoff", "ring ", "nest ")) return "iot";
        if (Has("roku", "vizio", "tcl ", "hisense", "sony", "lg electronics", "amazon")) return "media";
        if (Has("apple", "samsung", "xiaomi", "oppo", "vivo", "oneplus", "google")) return "phoneOrComputer";
        if (Has("intel", "realtek", "dell", "lenovo", "hewlett", "asustek", "micro-star", "gigabyte", "liteon", "azurewave", "microsoft")) return "computer";
        return "unknown";
    }
}
