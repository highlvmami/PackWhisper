using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>BGP (TCP 179): how internet providers exchange routes.</summary>
public sealed class BgpDissector : IProtocolDissector
{
    private static readonly string[] Types = ["?", "OPEN", "UPDATE", "NOTIFICATION", "KEEPALIVE", "ROUTE-REFRESH"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.bgp", "BGP", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Tcp(c) && c.Length >= 19 && Dx.Port(c, 179) && c.Data[..16].ToArray().All(b => b == 0xFF);

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        int type = d[18];
        var name = type < Types.Length ? Types[type] : $"type {type}";
        var fields = new List<ProtocolField>
        {
            new("bgp.length", Dx.U16(d, 16).ToString(), c.Offset + 16, 2),
            new("bgp.type", $"{name} ({type})", c.Offset + 18, 1),
        };
        if (type == 1 && d.Length >= 29)
        {
            fields.Add(new("bgp.version", d[19].ToString(), c.Offset + 19, 1));
            fields.Add(new("bgp.as", Dx.U16(d, 20).ToString(), c.Offset + 20, 2));
            fields.Add(new("bgp.hold_time", $"{Dx.U16(d, 22)} s", c.Offset + 22, 2));
            fields.Add(new("bgp.identifier", $"{d[24]}.{d[25]}.{d[26]}.{d[27]}", c.Offset + 24, 4));
        }
        else if (type == 3 && d.Length >= 21) fields.Add(new("bgp.error", $"code {d[19]}, subcode {d[20]}", c.Offset + 19, 2));

        return Dx.Done(c, ProtocolIds.Bgp, "BGP", "BGP " + name, fields);
    }
}

/// <summary>OSPF (IP protocol 89): routers inside one organisation find each other and share their link state.</summary>
public sealed class OspfDissector : IProtocolDissector
{
    private static readonly string[] Types = ["?", "Hello", "Database Description", "Link State Request", "Link State Update", "Link State Ack"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ospf", "OSPF", BuiltInDissectors.Version, [ProtocolIds.Ospf], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 24 && c.Data[0] is 2 or 3;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        int type = d[1];
        var name = type < Types.Length ? Types[type] : $"type {type}";
        var fields = new List<ProtocolField>
        {
            new("ospf.version", d[0].ToString(), c.Offset, 1),
            new("ospf.type", $"{name} ({type})", c.Offset + 1, 1),
            new("ospf.router_id", $"{d[4]}.{d[5]}.{d[6]}.{d[7]}", c.Offset + 4, 4),
            new("ospf.area", $"{d[8]}.{d[9]}.{d[10]}.{d[11]}", c.Offset + 8, 4),
        };
        return Dx.Done(c, ProtocolIds.Ospf, "OSPF", $"OSPF {name} from {d[4]}.{d[5]}.{d[6]}.{d[7]}", fields);
    }
}

/// <summary>VRRP (IP protocol 112): two routers share one gateway address so that one can take over.</summary>
public sealed class VrrpDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.vrrp", "VRRP", BuiltInDissectors.Version, [ProtocolIds.Vrrp], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 8 && c.Data[0] >> 4 is 2 or 3;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var fields = new List<ProtocolField>
        {
            new("vrrp.version", (d[0] >> 4).ToString(), c.Offset, 1),
            new("vrrp.vrid", d[1].ToString(), c.Offset + 1, 1),
            new("vrrp.priority", d[2] == 255 ? "255 (address owner)" : d[2].ToString(), c.Offset + 2, 1),
        };
        return Dx.Done(c, ProtocolIds.Vrrp, "VRRP", $"VRRP advertisement, group {d[1]}, priority {d[2]}", fields);
    }
}

/// <summary>RADIUS (UDP 1812/1813): login checks for Wi-Fi and VPN. The password inside is hidden by the protocol itself.</summary>
public sealed class RadiusDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Codes = new()
    {
        [1] = "Access-Request", [2] = "Access-Accept", [3] = "Access-Reject", [4] = "Accounting-Request",
        [5] = "Accounting-Response", [11] = "Access-Challenge", [12] = "Status-Server", [13] = "Status-Client",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.radius", "RADIUS", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && c.Length >= 20 && Dx.Port(c, 1812, 1813, 1645, 1646) && Codes.ContainsKey(c.Data[0]) && Dx.U16(c.Data, 2) <= c.Length;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var name = Codes[d[0]];
        var fields = new List<ProtocolField>
        {
            new("radius.code", $"{name} ({d[0]})", c.Offset, 1),
            new("radius.identifier", d[1].ToString(), c.Offset + 1, 1),
            new("radius.length", Dx.U16(d, 2).ToString(), c.Offset + 2, 2),
        };
        var pos = 20;
        var end = Math.Min(Dx.U16(d, 2), d.Length);
        while (pos + 2 <= end && d[pos + 1] >= 2 && pos + d[pos + 1] <= end)
        {
            if (d[pos] == 1) fields.Add(new("radius.user_name", Encoding.UTF8.GetString(d.Slice(pos + 2, d[pos + 1] - 2)), c.Offset + pos + 2, d[pos + 1] - 2));
            pos += d[pos + 1];
        }

        return Dx.Done(c, ProtocolIds.Radius, "RADIUS", "RADIUS " + name, fields);
    }
}

/// <summary>Kerberos (port 88): ticket-based login of Windows domains and many Unix networks.</summary>
public sealed class KerberosDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Messages = new()
    {
        [0x6A] = "AS-REQ (login request)", [0x6B] = "AS-REP (login reply)", [0x6C] = "TGS-REQ (service ticket request)",
        [0x6D] = "TGS-REP (service ticket reply)", [0x6E] = "AP-REQ", [0x6F] = "AP-REP", [0x7E] = "KRB-ERROR",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.kerberos", "Kerberos", BuiltInDissectors.Version, [ProtocolIds.UdpPayload, ProtocolIds.TcpPayload], Priority: 9);

    private static int Start(DissectionContext c) => Dx.Tcp(c) && c.Length >= 5 && Dx.U32(c.Data, 0) + 4 <= c.Length + 1 ? 4 : 0;

    public bool CanDissect(DissectionContext c) => c.Length >= 8 && Dx.Port(c, 88) && Messages.ContainsKey(c.Data[Start(c)]);

    public DissectionResult Dissect(DissectionContext c)
    {
        var s = Start(c);
        var message = Messages[c.Data[s]];
        var fields = new List<ProtocolField> { new("kerberos.message", message, c.Offset + s, 1) };
        return Dx.Done(c, ProtocolIds.Kerberos, "Kerberos", "Kerberos " + message, fields);
    }
}

/// <summary>LDAP (TCP 389): directory lookups and logins (Active Directory).</summary>
public sealed class LdapDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Operations = new()
    {
        [0x60] = "bindRequest", [0x61] = "bindResponse", [0x42] = "unbindRequest", [0x63] = "searchRequest",
        [0x64] = "searchResultEntry", [0x65] = "searchResultDone", [0x66] = "modifyRequest", [0x67] = "modifyResponse",
        [0x68] = "addRequest", [0x69] = "addResponse", [0x4A] = "delRequest", [0x6B] = "delResponse", [0x77] = "extendedRequest", [0x78] = "extendedResponse",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ldap", "LDAP", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 9);

    private static bool Parse(ReadOnlySpan<byte> d, out int id, out int op, out int opPos)
    {
        id = 0;
        op = 0;
        opPos = 0;
        var pos = 1;
        if (d.Length < 7 || d[0] != 0x30 || Dx.BerLength(d, ref pos) < 0 || pos + 3 >= d.Length || d[pos] != 0x02) return false;
        pos++;
        var il = Dx.BerLength(d, ref pos);
        if (il is < 1 or > 4 || pos + il >= d.Length) return false;
        for (var i = 0; i < il; i++) id = (id << 8) | d[pos + i];
        pos += il;
        op = d[pos];
        opPos = pos;
        return Operations.ContainsKey(op);
    }

    public bool CanDissect(DissectionContext c) => Dx.Tcp(c) && Dx.Port(c, 389) && Parse(c.Data, out _, out _, out _);

    public DissectionResult Dissect(DissectionContext c)
    {
        Parse(c.Data, out var id, out var op, out var opPos);
        var fields = new List<ProtocolField>
        {
            new("ldap.message_id", id.ToString(), c.Offset, 1),
            new("ldap.operation", Operations[op], c.Offset + opPos, 1),
        };
        return Dx.Done(c, ProtocolIds.Ldap, "LDAP", $"LDAP {Operations[op]} (id {id})", fields);
    }
}
