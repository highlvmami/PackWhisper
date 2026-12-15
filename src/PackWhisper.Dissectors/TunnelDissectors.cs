using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>GRE (IP protocol 47): wraps another protocol, used by some VPNs and tunnels.</summary>
public sealed class GreDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.gre", "GRE", BuiltInDissectors.Version, [ProtocolIds.Gre], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 4;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var flags = Dx.U16(d, 0);
        var proto = Dx.U16(d, 2);
        var length = 4 + ((flags & 0x8000) != 0 ? 4 : 0) + ((flags & 0x2000) != 0 ? 4 : 0) + ((flags & 0x1000) != 0 ? 4 : 0);
        var inner = proto switch { 0x0800 => ProtocolIds.Ipv4, 0x86DD => ProtocolIds.Ipv6, 0x6558 => ProtocolIds.Ethernet, _ => null };
        var fields = new List<ProtocolField> { new("gre.protocol", $"{Formatting.Hex(proto, 4)} ({Formatting.EtherTypeName(proto)})", c.Offset + 2, 2) };
        var layer = new ProtocolLayer(ProtocolIds.Gre, "GRE", c.Offset, Math.Min(length, c.Length), c.Length, $"GRE tunnel carrying {Formatting.EtherTypeName(proto)}", fields);
        return length < c.Length && inner is not null
            ? new DissectionResult(layer, inner, c.Offset + length, c.Length - length)
            : DissectionResult.Final(layer);
    }
}

/// <summary>IPsec ESP (IP protocol 50) and AH (51): the content is encrypted or authenticated, only SPI and sequence number are visible.</summary>
public sealed class IpsecDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ipsec", "IPsec", BuiltInDissectors.Version, [ProtocolIds.Esp, ProtocolIds.Ah], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 8;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var esp = c.ProtocolHint == ProtocolIds.Esp;
        var o = esp ? 0 : 4;
        var fields = new List<ProtocolField>
        {
            new("ipsec.spi", Formatting.Hex((int)Dx.U32(d, o), 8), c.Offset + o, 4),
            new("ipsec.sequence", Dx.U32(d, o + 4).ToString(), c.Offset + o + 4, 4),
        };
        var name = esp ? "ESP" : "AH";
        return Dx.Done(c, esp ? ProtocolIds.Esp : ProtocolIds.Ah, name, $"IPsec {name} SPI {Formatting.Hex((int)Dx.U32(d, o), 8)}" + (esp ? " (encrypted)" : ""), fields);
    }
}

/// <summary>WireGuard (UDP, usually 51820): modern VPN. Handshake messages are recognised by their fixed sizes.</summary>
public sealed class WireGuardDissector : IProtocolDissector
{
    private static readonly string[] Names = ["?", "Handshake initiation", "Handshake response", "Cookie reply", "Transport data"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.wireguard", "WireGuard", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 8);

    public bool CanDissect(DissectionContext c)
    {
        var d = c.Data;
        if (!Dx.Udp(c) || c.Length < 32 || d[0] is < 1 or > 4 || d[1] != 0 || d[2] != 0 || d[3] != 0) return false;
        return d[0] switch
        {
            1 => c.Length == 148,
            2 => c.Length == 92,
            3 => c.Length == 64,
            _ => Dx.Port(c, 51820) && c.Length % 16 == 0,
        };
    }

    public DissectionResult Dissect(DissectionContext c)
    {
        int type = c.Data[0];
        var fields = new List<ProtocolField> { new("wireguard.type", $"{Names[type]} ({type})", c.Offset, 1) };
        return Dx.Done(c, ProtocolIds.WireGuard, "WireGuard", "WireGuard " + Names[type], fields);
    }
}

/// <summary>OpenVPN (port 1194): control and data packets are told apart by the opcode in the first byte.</summary>
public sealed class OpenVpnDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Opcodes = new()
    {
        [1] = "Control hard reset client v1", [2] = "Control hard reset server v1", [3] = "Control soft reset", [4] = "Control",
        [5] = "Acknowledgement", [6] = "Data v1", [7] = "Control hard reset client v2", [8] = "Control hard reset server v2", [9] = "Data v2",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.openvpn", "OpenVPN", BuiltInDissectors.Version, [ProtocolIds.UdpPayload, ProtocolIds.TcpPayload], Priority: 8);

    private static int Start(DissectionContext c) => Dx.Tcp(c) ? 2 : 0;

    public bool CanDissect(DissectionContext c) => Dx.Port(c, 1194) && c.Length > Start(c) && Opcodes.ContainsKey(c.Data[Start(c)] >> 3);

    public DissectionResult Dissect(DissectionContext c)
    {
        var s = Start(c);
        var op = c.Data[s] >> 3;
        var fields = new List<ProtocolField>
        {
            new("openvpn.opcode", Opcodes[op], c.Offset + s, 1),
            new("openvpn.key_id", (c.Data[s] & 7).ToString(), c.Offset + s, 1),
        };
        return Dx.Done(c, ProtocolIds.OpenVpn, "OpenVPN", "OpenVPN " + Opcodes[op], fields);
    }
}

/// <summary>VXLAN (UDP 4789): carries whole Ethernet frames over IP between data centre switches.</summary>
public sealed class VxlanDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.vxlan", "VXLAN", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && c.Length > 8 && Dx.Port(c, 4789) && (c.Data[0] & 0x08) != 0;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var vni = (d[4] << 16) | (d[5] << 8) | d[6];
        var layer = new ProtocolLayer(ProtocolIds.Vxlan, "VXLAN", c.Offset, 8, c.Length, $"VXLAN network {vni}",
            [new("vxlan.vni", vni.ToString(), c.Offset + 4, 3)]);
        return new DissectionResult(layer, ProtocolIds.Ethernet, c.Offset + 8, c.Length - 8);
    }
}
