using System.Buffers.Binary;
using System.Net;
using System.Text;
using PackWhisper.Capture.Files;
using PackWhisper.Core.Packets;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Capture.Tests;

/// <summary>M3: anonymised export.</summary>
public class AnonymizerTests
{
    private static ushort Sum(ReadOnlySpan<byte> d, uint start = 0)
    {
        var sum = start;
        for (var i = 0; i + 1 < d.Length; i += 2) sum += (uint)(d[i] << 8 | d[i + 1]);
        if (d.Length % 2 == 1) sum += (uint)(d[^1] << 8);
        while (sum >> 16 != 0) sum = (sum & 0xFFFF) + (sum >> 16);
        return (ushort)sum; // 0xFFFF means "valid"
    }

    private static byte[] Query(string name)
    {
        var m = new List<byte> { 0x12, 0x34, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.Split('.')) { m.Add((byte)label.Length); m.AddRange(Encoding.ASCII.GetBytes(label)); }
        m.AddRange([0, 0, 1, 0, 1]);
        return m.ToArray();
    }

    [Fact]
    public void Same_address_gets_the_same_pseudonym_and_private_stays_private()
    {
        var a = Raw(Ipv4Tcp("192.168.1.10", "93.184.216.34", 5000, 443, 1, 0, Syn));
        var b = Raw(Ipv4Tcp("93.184.216.34", "192.168.1.10", 443, 5000, 1, 2, Syn | Ack));
        var anonymizer = new PacketAnonymizer(new AnonymizeOptions());
        var x = anonymizer.Apply(a)!.Data;
        var y = anonymizer.Apply(b)!.Data;

        Assert.Equal(x[26..30], y[30..34]); // source of a == destination of b
        Assert.Equal(x[30..34], y[26..30]);
        Assert.Equal(10, x[26]);            // private stays in private space
        Assert.Equal(11, x[30]);            // public stays outside it
        Assert.NotEqual(new byte[] { 192, 168, 1, 10 }, x[26..30]);
        Assert.Equal(2, anonymizer.Report.IpAddresses);
        Assert.Equal(2, anonymizer.Report.MacAddresses);
    }

    [Fact]
    public void Checksums_stay_valid_and_payload_is_cleared()
    {
        var payload = Encoding.ASCII.GetBytes("GET /secret HTTP/1.1\r\nHost: example.org\r\n\r\n");
        var packet = Raw(Ipv4Tcp("10.0.0.5", "203.0.113.9", 5000, 80, 1, 0, Psh | Ack, payload));
        var result = new PacketAnonymizer(new AnonymizeOptions()).Apply(packet)!.Data;

        Assert.DoesNotContain("secret", Encoding.ASCII.GetString(result));
        Assert.Equal(packet.Data.Length, result.Length);
        Assert.Equal(0xFFFF, Sum(result.AsSpan(14, 20)));
        var seg = result.AsSpan(34);
        var pseudo = (uint)(Sum(result.AsSpan(26, 8)) == 0xFFFF ? 0 : 0) + Raw16(result, 26) + Raw16(result, 28) + Raw16(result, 30) + Raw16(result, 32) + 6u + (uint)seg.Length;
        Assert.Equal(0xFFFF, Sum(seg, pseudo));
    }

    private static uint Raw16(byte[] d, int at) => (uint)(d[at] << 8 | d[at + 1]);

    [Fact]
    public void Dns_names_are_replaced_by_same_length_pseudonyms_when_payload_is_kept()
    {
        var packet = Raw(Ipv4Udp("192.168.0.2", "8.8.8.8", 40000, 53, Query("mail.secret-company.com")));
        var options = new AnonymizeOptions(RemovePayload: false);
        var anonymizer = new PacketAnonymizer(options);
        var result = anonymizer.Apply(packet)!.Data;
        var text = Encoding.ASCII.GetString(result);

        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("mail", text);
        Assert.Equal(packet.Data.Length, result.Length);
        Assert.Equal(3, anonymizer.Report.DnsNames);
        Assert.Equal(4, result[42 + 12]); // label length byte is untouched
        Assert.Equal(0xFFFF, Sum(result.AsSpan(14, 20)));
    }

    [Fact]
    public void Notes_are_dropped_and_time_is_moved_to_year_2000()
    {
        var packet = Raw(Ipv4Udp("10.0.0.1", "10.0.0.2", 1, 2, [1, 2, 3])) with { Comment = "private note" };
        var anonymizer = new PacketAnonymizer(new AnonymizeOptions());
        var one = anonymizer.Apply(packet)!;
        var two = anonymizer.Apply(Raw(Ipv4Udp("10.0.0.1", "10.0.0.2", 1, 2, [1]), secondsOffset: 5))!;

        Assert.Null(one.Comment);
        Assert.Equal(2000, one.Timestamp.Year);
        Assert.Equal(TimeSpan.FromSeconds(5), two.Timestamp - one.Timestamp);
    }

    [Fact]
    public void Broadcast_and_multicast_stay_readable_and_unknown_frames_are_cleared()
    {
        var arp = new byte[28];
        BinaryPrimitives.WriteUInt16BigEndian(arp, 1);
        BinaryPrimitives.WriteUInt16BigEndian(arp.AsSpan(2), 0x0800);
        arp[4] = 6; arp[5] = 4; arp[7] = 1;
        MacA.CopyTo(arp, 8); IPAddress.Parse("192.168.1.2").GetAddressBytes().CopyTo(arp, 14);
        IPAddress.Parse("192.168.1.1").GetAddressBytes().CopyTo(arp, 24);
        var frame = Ethernet(0x0806, arp, MacA, [0xff, 0xff, 0xff, 0xff, 0xff, 0xff]);
        var result = new PacketAnonymizer(new AnonymizeOptions()).Apply(Raw(frame))!.Data;
        Assert.Equal(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff }, result[..6]);
        Assert.NotEqual(MacA, result[6..12]);
        Assert.NotEqual(MacA, result[22..28]);
        Assert.Equal(10, result[28]);

        var lldp = Ethernet(0x88CC, Encoding.ASCII.GetBytes("my-laptop-name"));
        var cleared = new PacketAnonymizer(new AnonymizeOptions()).Apply(Raw(lldp))!.Data;
        Assert.All(cleared[14..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void Unsupported_link_types_are_left_out()
    {
        var result = new PacketAnonymizer(new AnonymizeOptions()).Apply(Raw([1, 2, 3, 4, 5, 6, 7, 8], (LinkType)147));
        Assert.Null(result);
    }

    [Fact]
    public void Ipv6_addresses_keep_their_kind()
    {
        var udp = Udp(1000, 2000, [9]);
        var packet = Raw(Ethernet(0x86DD, Ipv6("fe80::1", "2606:4700::1111", 17, udp)));
        var anonymizer = new PacketAnonymizer(new AnonymizeOptions());
        var result = anonymizer.Apply(packet)!.Data;
        Assert.Equal(0xFE, result[22]);   // link-local source stays link-local
        Assert.Equal(0x20, result[38]);   // public destination maps to 2001:db8::
        Assert.Equal(0x01, result[39]);
    }
}
