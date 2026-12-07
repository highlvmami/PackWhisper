using System.Net;
using System.Net.Sockets;

namespace PackWhisper.Tools.Geo;

/// <summary>Where an IP address is, as far as the offline database knows (country level).</summary>
/// <param name="CountryCode">ISO 3166-1 alpha-2, e.g. "DE".</param>
public sealed record GeoInfo(string CountryCode);

/// <summary>
/// Offline IP → country lookup (C5, J6) over the free DB-IP "IP to Country Lite" data.
///
/// File format ("PWGEO1", little endian), produced by <c>scripts/geoip/build_geoip.py</c>:
/// <code>
/// "PWGEO1"  u32 v4Count  u32 v6Count  u16 countryCount  countryCount × 2 ASCII bytes
/// v4Count × u32 start,  v4Count × u32 end,  v4Count × u16 country index
/// v6Count × u64 start,  v6Count × u64 end,  v6Count × u16 country index
/// </code>
/// IPv6 ranges keep only the upper 64 bits of an address: country allocations are always
/// /32 or larger, so nothing is lost for a country-level answer.
///
/// Ranges are sorted and disjoint, so a lookup is one binary search: the last range whose
/// start is ≤ the address, accepted when the address is ≤ its end.
/// Data licence: CC BY 4.0, attribution to DB-IP.com is required (shown in the UI).
/// </summary>
public sealed class GeoIpDatabase
{
    public const string FileName = "dbip-country.pwgeo";
    public const string Attribution = "IP Geolocation by DB-IP (db-ip.com), CC BY 4.0";

    private static readonly byte[] Magic = "PWGEO1"u8.ToArray();

    private readonly string[] _countries;
    private readonly uint[] _v4Start, _v4End;
    private readonly ushort[] _v4Country;
    private readonly ulong[] _v6Start, _v6End;
    private readonly ushort[] _v6Country;

    private GeoIpDatabase(string[] countries, uint[] v4s, uint[] v4e, ushort[] v4c, ulong[] v6s, ulong[] v6e, ushort[] v6c)
    {
        _countries = countries;
        _v4Start = v4s; _v4End = v4e; _v4Country = v4c;
        _v6Start = v6s; _v6End = v6e; _v6Country = v6c;
    }

    public int RangeCount => _v4Start.Length + _v6Start.Length;

    /// <summary>Loads the database next to the app (<c>content/geoip/</c>); null when the geoip component is not installed.</summary>
    public static GeoIpDatabase? TryLoadFromContent(string contentRoot)
    {
        var path = Path.Combine(contentRoot, "content", "geoip", FileName);
        if (!File.Exists(path)) return null;
        try { return Load(File.ReadAllBytes(path)); }
        catch (InvalidDataException) { return null; }
    }

    public static GeoIpDatabase Load(byte[] data)
    {
        if (data.Length < Magic.Length + 10 || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("Not a PackWhisper GeoIP file.");

        var at = Magic.Length;
        var v4Count = checked((int)BitConverter.ToUInt32(data, at)); at += 4;
        var v6Count = checked((int)BitConverter.ToUInt32(data, at)); at += 4;
        var countryCount = BitConverter.ToUInt16(data, at); at += 2;

        var expected = (long)at + countryCount * 2L + v4Count * 10L + v6Count * 18L;
        if (expected != data.Length) throw new InvalidDataException("GeoIP file has the wrong size.");

        var countries = new string[countryCount];
        for (var i = 0; i < countryCount; i++, at += 2) countries[i] = System.Text.Encoding.ASCII.GetString(data, at, 2);

        T[] Read<T>(int count, int size) where T : struct
        {
            var result = new T[count];
            Buffer.BlockCopy(data, at, result, 0, count * size);
            at += count * size;
            return result;
        }

        var v4s = Read<uint>(v4Count, 4);
        var v4e = Read<uint>(v4Count, 4);
        var v4c = Read<ushort>(v4Count, 2);
        var v6s = Read<ulong>(v6Count, 8);
        var v6e = Read<ulong>(v6Count, 8);
        var v6c = Read<ushort>(v6Count, 2);

        foreach (var index in v4c.Concat(v6c))
            if (index >= countryCount) throw new InvalidDataException("GeoIP file has an invalid country index.");
        return new GeoIpDatabase(countries, v4s, v4e, v4c, v6s, v6e, v6c);
    }

    /// <summary>Country of a public address, or null for private/unknown addresses and misses.</summary>
    public GeoInfo? Lookup(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (PackWhisper.Core.Tracking.LocalAddressPolicy.IsPrivate(address)) return null;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            var value = (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
            var i = Floor(_v4Start, value);
            return i >= 0 && value <= _v4End[i] ? new GeoInfo(_countries[_v4Country[i]]) : null;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            ulong value = 0;
            for (var k = 0; k < 8; k++) value = value << 8 | b[k];
            var i = Floor(_v6Start, value);
            return i >= 0 && value <= _v6End[i] ? new GeoInfo(_countries[_v6Country[i]]) : null;
        }

        return null;
    }

    /// <summary>Index of the last element ≤ value, or -1.</summary>
    private static int Floor<T>(T[] sorted, T value) where T : IComparable<T>
    {
        int lo = 0, hi = sorted.Length - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            if (sorted[mid].CompareTo(value) <= 0) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }

        return found;
    }

    /// <summary>Serialises ranges into the file format; used by the tests and the build script's reference.</summary>
    public static byte[] Build(IReadOnlyList<(uint Start, uint End, string Country)> v4, IReadOnlyList<(ulong Start, ulong End, string Country)> v6)
    {
        var countries = v4.Select(r => r.Country).Concat(v6.Select(r => r.Country)).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Magic);
        w.Write((uint)v4.Count);
        w.Write((uint)v6.Count);
        w.Write((ushort)countries.Count);
        foreach (var c in countries) w.Write(System.Text.Encoding.ASCII.GetBytes(c));
        foreach (var r in v4) w.Write(r.Start);
        foreach (var r in v4) w.Write(r.End);
        foreach (var r in v4) w.Write((ushort)countries.IndexOf(r.Country));
        foreach (var r in v6) w.Write(r.Start);
        foreach (var r in v6) w.Write(r.End);
        foreach (var r in v6) w.Write((ushort)countries.IndexOf(r.Country));
        return ms.ToArray();
    }
}
