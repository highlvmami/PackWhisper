using System.Net;
using System.Net.Sockets;
using PackWhisper.Tools.Geo;

namespace PackWhisper.Tools.Net;

/// <param name="Kind">An i18n suffix: public, private, loopback, linkLocal, sharedSpace, multicast, documentation, reserved, unspecified, broadcast, benchmarking, uniqueLocal.</param>
/// <param name="IsPublic">True only for addresses that can be reached over the internet.</param>
public sealed record IpInfoResult(string Input, string Address, string Version, string Kind, bool IsPublic, string? Country, string Binary, string Hex, string? ReverseName, string Subnet);

/// <summary>J6 — what an IP address is, without asking anyone: the class of address and, for public ones, the country from the offline database.</summary>
public static class IpInfo
{
    public static IpInfoResult? Describe(string input, GeoIpDatabase? geo, string? reverseName = null)
    {
        input = (input ?? "").Trim();
        if (input.Length is 0 or > 60 || input.Contains('%') || !IPAddress.TryParse(input, out var ip)) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var kind = Classify(ip);
        var isPublic = kind == "public";
        var info = SubnetCalculator.Describe(ip, ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
        var country = isPublic ? geo?.Lookup(ip)?.CountryCode : null;
        return new IpInfoResult(input, ip.ToString(), info.Version, kind, isPublic, country, info.BinaryAddress, Convert.ToHexString(ip.GetAddressBytes()), reverseName, "");
    }

    public static string Classify(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            if (b.All(x => x == 255)) return "broadcast";
            return b[0] switch
            {
                0 => b.All(x => x == 0) ? "unspecified" : "reserved",
                10 => "private",
                127 => "loopback",
                100 when b[1] is >= 64 and <= 127 => "sharedSpace",
                169 when b[1] == 254 => "linkLocal",
                172 when b[1] is >= 16 and <= 31 => "private",
                192 when b[1] == 168 => "private",
                192 when b[1] == 0 && b[2] == 0 => "reserved",
                192 when b[1] == 0 && b[2] == 2 => "documentation",
                198 when b[1] is 18 or 19 => "benchmarking",
                198 when b[1] == 51 && b[2] == 100 => "documentation",
                203 when b[1] == 0 && b[2] == 113 => "documentation",
                >= 224 and <= 239 => "multicast",
                >= 240 => "reserved",
                _ => "public",
            };
        }
        if (ip.Equals(IPAddress.IPv6Loopback)) return "loopback";
        if (ip.Equals(IPAddress.IPv6Any)) return "unspecified";
        if (b[0] == 0xff) return "multicast";
        if (b[0] == 0xfe && (b[1] & 0xc0) == 0x80) return "linkLocal";
        if ((b[0] & 0xfe) == 0xfc) return "uniqueLocal";
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) return "documentation";
        // Only 2000::/3 is handed out as global unicast today.
        return (b[0] & 0xe0) == 0x20 ? "public" : "reserved";
    }
}
