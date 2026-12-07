using System.Net;
using PackWhisper.Tools.Geo;

namespace PackWhisper.Tools.Tests;

/// <summary>Offline IP → country lookup (C5, J6).</summary>
public class GeoIpDatabaseTests
{
    private static GeoIpDatabase Sample() => GeoIpDatabase.Load(GeoIpDatabase.Build(
        [
            (0x01000000u, 0x010000FFu, "AU"),   // 1.0.0.0 - 1.0.0.255
            (0x01000100u, 0x010003FFu, "CN"),   // 1.0.1.0 - 1.0.3.255
            (0x08080800u, 0x080808FFu, "US"),   // 8.8.8.0/24
        ],
        [
            (0x2001_0DB8_0000_0000ul, 0x2001_0DB8_FFFF_FFFFul, "DE"),
        ]));

    [Theory]
    [InlineData("1.0.0.7", "AU")]
    [InlineData("1.0.0.255", "AU")]
    [InlineData("1.0.1.0", "CN")]
    [InlineData("1.0.3.255", "CN")]
    [InlineData("8.8.8.8", "US")]
    public void Finds_the_country_of_an_ipv4_address(string ip, string country) =>
        Assert.Equal(country, Sample().Lookup(IPAddress.Parse(ip))?.CountryCode);

    [Theory]
    [InlineData("1.0.4.0")]      // just after the last CN range
    [InlineData("0.255.255.255")] // before everything
    [InlineData("9.9.9.9")]      // in a gap
    public void Returns_null_for_addresses_outside_every_range(string ip) =>
        Assert.Null(Sample().Lookup(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("10.1.2.3")]
    [InlineData("192.168.1.10")]
    [InlineData("127.0.0.1")]
    [InlineData("fe80::1")]
    public void Never_places_private_addresses_on_the_map(string ip) =>
        Assert.Null(Sample().Lookup(IPAddress.Parse(ip)));

    [Fact]
    public void Looks_up_ipv6_by_the_upper_64_bits_and_unwraps_mapped_ipv4()
    {
        var db = Sample();
        Assert.Equal("DE", db.Lookup(IPAddress.Parse("2001:db8:1234::1"))?.CountryCode);
        Assert.Null(db.Lookup(IPAddress.Parse("2001:db9::1")));
        Assert.Equal("US", db.Lookup(IPAddress.Parse("::ffff:8.8.8.8"))?.CountryCode);
    }

    [Fact]
    public void Rejects_files_that_are_not_geoip_data_or_are_truncated()
    {
        Assert.Throws<InvalidDataException>(() => GeoIpDatabase.Load([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]));
        var good = GeoIpDatabase.Build([(1u, 2u, "AU")], []);
        Assert.Throws<InvalidDataException>(() => GeoIpDatabase.Load(good[..^1]));
    }

    [Fact]
    public void Loading_from_a_missing_content_folder_gives_null() =>
        Assert.Null(GeoIpDatabase.TryLoadFromContent(Path.Combine(Path.GetTempPath(), "pw-no-such-folder")));
}
