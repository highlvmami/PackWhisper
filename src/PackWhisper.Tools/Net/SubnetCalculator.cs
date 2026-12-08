using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;

namespace PackWhisper.Tools.Net;

/// <summary>One network, described the way a textbook exercise asks for it (J5).</summary>
/// <param name="Version">"4" or "6".</param>
/// <param name="TotalAddresses">Count as text: a /64 holds more than a long can carry.</param>
/// <param name="Netmask">IPv4 only; empty for IPv6.</param>
/// <param name="Broadcast">IPv4 only; empty for IPv6.</param>
/// <param name="BinaryAddress">The address in binary: dotted octets for IPv4, groups of 16 bits for IPv6. The first <c>Prefix</c> bits are the network part.</param>
public sealed record SubnetInfo(
    string Version, string Input, string Address, string Network, int Prefix, string Netmask, string Wildcard, string Broadcast,
    string FirstUsable, string LastUsable, string TotalAddresses, string UsableHosts, string BinaryAddress, string BinaryNetwork, string BinaryMask);

/// <param name="Name">Label the user gave the part, or empty.</param>
/// <param name="Requested">Hosts asked for (VLSM); 0 for an equal split.</param>
public sealed record SubnetPart(string Name, int Requested, SubnetInfo Subnet);

public sealed record SubnetSplit(IReadOnlyList<SubnetPart> Parts, string? Error, string? ErrorKey);

/// <summary>
/// J5 — subnet maths for IPv4 and IPv6 (Kurose &amp; Ross §4.3.3). Everything is integer arithmetic on the address:
/// network = address AND mask, broadcast = network OR (NOT mask). IPv4 usable hosts are total − 2, except /31 (2, RFC 3021) and /32 (1).
/// </summary>
public static class SubnetCalculator
{
    public const int MaxParts = 1024;

    /// <summary>
    /// Reads "192.168.1.10/24", "192.168.1.10/255.255.255.0", "192.168.1.10 255.255.255.0" or "2001:db8::1/64".
    /// A plain IPv4 address without a mask is treated as /32 (and IPv6 as /128). Returns null when it makes no sense.
    /// </summary>
    public static SubnetInfo? Parse(string input)
    {
        input = (input ?? "").Trim();
        if (input.Length is 0 or > 100) return null;
        string addressText = input, maskText = "";
        var slash = input.IndexOf('/');
        if (slash >= 0) { addressText = input[..slash].Trim(); maskText = input[(slash + 1)..].Trim(); }
        else if (input.Contains(' ')) { var parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); if (parts.Length == 2) { addressText = parts[0]; maskText = parts[1]; } }
        if (!IPAddress.TryParse(addressText, out var ip) || addressText.Contains('%')) return null;
        if (ip.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)) return null;
        var bits = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        int prefix;
        if (maskText.Length == 0) prefix = bits;
        else if (int.TryParse(maskText, out var n)) prefix = n;
        else if (bits == 32 && TryMaskToPrefix(maskText, out var fromMask)) prefix = fromMask;
        else return null;
        if (prefix < 0 || prefix > bits) return null;
        return Describe(ip, prefix, input);
    }

    public static SubnetInfo Describe(IPAddress ip, int prefix, string input = "")
    {
        var bits = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        var value = ToNumber(ip);
        var mask = Mask(bits, prefix);
        var network = value & mask;
        var hostBits = bits - prefix;
        var last = network | (Full(bits) ^ mask);
        var total = BigInteger.One << hostBits;
        BigInteger first, end, usable;
        if (bits == 32)
        {
            if (prefix == 32) { first = end = network; usable = 1; }
            else if (prefix == 31) { first = network; end = last; usable = 2; }
            else { first = network + 1; end = last - 1; usable = total - 2; }
        }
        else { first = network; end = last; usable = total; } // IPv6 has no broadcast; every address is usable (the subnet-router anycast aside)
        return new SubnetInfo(
            bits == 32 ? "4" : "6", input.Length > 0 ? input : $"{ip}/{prefix}", ip.ToString(), Text(network, bits), prefix,
            bits == 32 ? Text(mask, 32) : "", bits == 32 ? Text(Full(32) ^ mask, 32) : "", bits == 32 ? Text(last, 32) : "",
            Text(first, bits), Text(end, bits), total.ToString(), usable.ToString(), Binary(value, bits), Binary(network, bits), Binary(mask, bits));
    }

    /// <summary>Splits a network into equal parts with a longer prefix (at most 1024 parts).</summary>
    public static SubnetSplit Divide(SubnetInfo net, int newPrefix)
    {
        var bits = net.Version == "4" ? 32 : 128;
        if (newPrefix <= net.Prefix || newPrefix > bits) return new([], "new prefix must be longer", "tools.subnet.errors.prefix");
        if (newPrefix - net.Prefix > 10) return new([], "too many parts", "tools.subnet.errors.tooMany");
        var start = ToNumber(IPAddress.Parse(net.Network));
        var step = BigInteger.One << (bits - newPrefix);
        var count = 1 << (newPrefix - net.Prefix);
        var parts = new List<SubnetPart>(count);
        for (var i = 0; i < count; i++)
            parts.Add(new SubnetPart($"#{i + 1}", 0, Describe(FromNumber(start + step * i, bits), newPrefix)));
        return new(parts, null, null);
    }

    /// <summary>
    /// Variable length subnet masks: every request gets the smallest block that holds its hosts (plus network and broadcast
    /// address), largest request first, blocks placed one after another from the start of the network. IPv4 only.
    /// </summary>
    public static SubnetSplit Vlsm(SubnetInfo net, IReadOnlyList<(string Name, int Hosts)> requests)
    {
        if (net.Version != "4") return new([], "IPv4 only", "tools.subnet.errors.ipv4Only");
        if (requests.Count == 0 || requests.Count > 64 || requests.Any(r => r.Hosts is < 1 or > 1 << 30)) return new([], "bad requests", "tools.subnet.errors.requests");
        var offset = ToNumber(IPAddress.Parse(net.Network));
        var end = offset + (BigInteger.One << (32 - net.Prefix));
        var parts = new List<SubnetPart>();
        foreach (var (name, hosts) in requests.Select((r, i) => (Name: string.IsNullOrWhiteSpace(r.Name) ? $"#{i + 1}" : r.Name.Trim(), r.Hosts)).OrderByDescending(r => r.Hosts))
        {
            var prefix = 32;
            while (prefix > 0 && UsableIn(prefix) < hosts) prefix--;
            var size = BigInteger.One << (32 - prefix);
            if (prefix < net.Prefix || offset + size > end) return new(parts, $"{name} does not fit", "tools.subnet.errors.noRoom");
            parts.Add(new SubnetPart(name, hosts, Describe(FromNumber(offset, 32), prefix)));
            offset += size;
        }
        return new(parts, null, null);
    }

    private static long UsableIn(int prefix) => prefix == 32 ? 1 : prefix == 31 ? 2 : (1L << (32 - prefix)) - 2;

    // ----- integer helpers -----

    internal static BigInteger ToNumber(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        return new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
    }

    internal static IPAddress FromNumber(BigInteger value, int bits)
    {
        var bytes = new byte[bits / 8];
        var raw = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        raw.CopyTo(bytes, bytes.Length - raw.Length);
        return new IPAddress(bytes);
    }

    private static BigInteger Full(int bits) => (BigInteger.One << bits) - 1;

    private static BigInteger Mask(int bits, int prefix) => prefix == 0 ? BigInteger.Zero : Full(bits) ^ ((BigInteger.One << (bits - prefix)) - 1);

    private static string Text(BigInteger value, int bits) => FromNumber(value, bits).ToString();

    private static string Binary(BigInteger value, int bits)
    {
        var sb = new StringBuilder();
        var group = bits == 32 ? 8 : 16;
        for (var i = bits - 1; i >= 0; i--)
        {
            sb.Append(((value >> i) & 1) == 1 ? '1' : '0');
            if (i > 0 && (bits - i) % group == 0) sb.Append(bits == 32 ? '.' : ':');
        }
        return sb.ToString();
    }

    /// <summary>"255.255.255.0" → 24. Only masks made of ones followed by zeros count.</summary>
    public static bool TryMaskToPrefix(string text, out int prefix)
    {
        prefix = 0;
        if (!IPAddress.TryParse(text, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var v = (uint)ToNumber(ip);
        var ones = System.Numerics.BitOperations.PopCount(v);
        if (v != (ones == 0 ? 0u : uint.MaxValue << (32 - ones))) return false;
        prefix = ones;
        return true;
    }
}
