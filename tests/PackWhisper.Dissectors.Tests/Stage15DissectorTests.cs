using System.Text;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Dissectors;
using PackWhisper.Plugin.Abstractions;
using static PackWhisper.TestSupport.PacketBuilder;

namespace PackWhisper.Dissectors.Tests;

public class Stage15DissectorTests
{
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    private static PacketInfo Decode(byte[] frame) => Pipeline.Decode(Raw(frame), 1);

    [Fact]
    public void Dhcpv6_solicit_is_named_with_its_options()
    {
        // Solicit, transaction id 0x010203, Client Identifier (2 bytes), Rapid Commit (0 bytes).
        byte[] payload = [1, 1, 2, 3, 0, 1, 0, 2, 0xAA, 0xBB, 0, 14, 0, 0];
        var p = Decode(Ipv4Udp("192.168.1.20", "192.168.1.1", 546, 547, payload));
        Assert.Equal("DHCPv6", p.Protocol);
        Assert.Contains("Solicit", p.Info);
        Assert.Contains("Client Identifier", p.Info);
        Assert.Contains(p.Layers[^1].Fields, f => f.Key == "dhcpv6.id" && f.Value == "0x010203");
    }

    [Fact]
    public void Ssdp_search_shows_the_target()
    {
        var text = "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nST: upnp:rootdevice\r\n\r\n";
        var p = Decode(Ipv4Udp("192.168.1.20", "239.255.255.250", 50000, 1900, Encoding.ASCII.GetBytes(text)));
        Assert.Equal("SSDP", p.Protocol);
        Assert.Equal("SSDP M-SEARCH upnp:rootdevice", p.Info);
    }

    private static byte[] Smb2(ushort command, uint flags, uint status)
    {
        var h = new byte[64];
        h[0] = 0xFE; h[1] = (byte)'S'; h[2] = (byte)'M'; h[3] = (byte)'B';
        BitConverter.GetBytes((ushort)64).CopyTo(h, 4);
        BitConverter.GetBytes(status).CopyTo(h, 8);
        BitConverter.GetBytes(command).CopyTo(h, 12);
        BitConverter.GetBytes(flags).CopyTo(h, 16);
        BitConverter.GetBytes(7UL).CopyTo(h, 24);
        return [0, 0, 0, 64, .. h];
    }

    [Fact]
    public void Smb2_commands_and_status_are_named()
    {
        var request = Decode(Ipv4Tcp("192.168.1.20", "192.168.1.30", 50000, 445, 1, 1, 0x18, Smb2(5, 0, 0)));
        Assert.Equal("SMB", request.Protocol);
        Assert.Equal("SMB2 Create Request", request.Info);

        var denied = Decode(Ipv4Tcp("192.168.1.30", "192.168.1.20", 445, 50000, 1, 1, 0x18, Smb2(5, 1, 0xC0000022)));
        Assert.Equal("SMB2 Create Response (Access denied)", denied.Info);
    }

    [Fact]
    public void Mdns_is_still_decoded_as_dns()
    {
        var p = Decode(Ipv4Udp("192.168.1.20", "224.0.0.251", 5353, 5353, PackWhisper.TestSupport.ProtocolPayloads.DnsQuery(0, "printer.local")));
        Assert.Equal("DNS", p.Protocol);
    }
}
