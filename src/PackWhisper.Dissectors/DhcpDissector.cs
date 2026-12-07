using System.Net;
using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// DHCP (RFC 2131/2132, Kurose &amp; Ross 4.3.3): how a computer gets its IP address.
/// "DORA": the client broadcasts Discover, servers answer with an Offer, the client
/// Requests one offer and the server confirms with Ack — which also carries the
/// subnet mask, the default gateway (router) and the DNS servers.
/// </summary>
public sealed class DhcpDissector : IProtocolDissector
{
    private const uint MagicCookie = 0x63825363;

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.dhcp", "DHCP", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 10);

    public bool CanDissect(DissectionContext context) =>
        context.Length >= 240 && (context.Facts.SourcePort is 67 or 68 || context.Facts.DestinationPort is 67 or 68)
        && Formatting.U32(context.Data, 236) == MagicCookie;

    public DissectionResult Dissect(DissectionContext context)
    {
        var d = context.Data;
        var o = context.Offset;
        int op = d[0];
        var xid = Formatting.U32(d, 4);
        var ciaddr = Formatting.Ip(d, 12, 4);
        var yiaddr = Formatting.Ip(d, 16, 4);
        var siaddr = Formatting.Ip(d, 20, 4);
        var chaddr = Formatting.Mac(d[28..]);
        var fields = new List<ProtocolField>
        {
            new("dhcp.type", op == 1 ? "Boot Request (1)" : "Boot Reply (2)", o, 1),
            new("dhcp.id", Formatting.Hex((int)xid, 8), o + 4, 4),
            new("dhcp.ip.client", ciaddr.ToString(), o + 12, 4),
            new("dhcp.ip.your", yiaddr.ToString(), o + 16, 4),
            new("dhcp.ip.server", siaddr.ToString(), o + 20, 4),
            new("dhcp.hw.mac_addr", chaddr, o + 28, 6),
        };

        int messageType = 0;
        IPAddress? serverId = null, mask = null, requested = null;
        var routers = new List<IPAddress>();
        var dns = new List<IPAddress>();
        TimeSpan? lease = null;
        string? hostName = null;
        var p = 240;
        while (p < d.Length)
        {
            int code = d[p];
            if (code == 255) break; // end
            if (code == 0)
            {
                p++; // pad
                continue;
            }

            if (p + 1 >= d.Length) break;
            int len = d[p + 1];
            if (p + 2 + len > d.Length) break;
            var v = d.Slice(p + 2, len);
            string? shown = null;
            switch (code)
            {
                case 53 when len == 1:
                    messageType = v[0];
                    shown = $"DHCP message type: {TypeName(messageType)} ({messageType})";
                    break;
                case 1 when len == 4:
                    mask = new IPAddress(v);
                    shown = $"Subnet mask: {mask}";
                    break;
                case 3:
                    for (var i = 0; i + 4 <= len; i += 4) routers.Add(new IPAddress(v.Slice(i, 4)));
                    shown = "Router: " + string.Join(", ", routers);
                    break;
                case 6:
                    for (var i = 0; i + 4 <= len; i += 4) dns.Add(new IPAddress(v.Slice(i, 4)));
                    shown = "Domain name server: " + string.Join(", ", dns);
                    break;
                case 12:
                    hostName = Encoding.ASCII.GetString(v);
                    shown = "Host name: " + hostName;
                    break;
                case 50 when len == 4:
                    requested = new IPAddress(v);
                    shown = $"Requested IP address: {requested}";
                    break;
                case 51 when len == 4:
                    lease = TimeSpan.FromSeconds(Formatting.U32(v, 0));
                    shown = $"IP address lease time: {lease.Value.TotalSeconds:0} s";
                    break;
                case 54 when len == 4:
                    serverId = new IPAddress(v);
                    shown = $"DHCP server identifier: {serverId}";
                    break;
            }

            fields.Add(new("dhcp.option", shown ?? $"Option {code} ({len} bytes)", o + p, 2 + len));
            p += 2 + len;
        }

        var message = new DhcpMessage(messageType, TypeName(messageType), xid, chaddr, ciaddr, yiaddr, serverId, mask,
            routers, dns, lease, requested, hostName);
        context.Facts.Messages.Add(message);
        context.Facts.TopProtocol = ProtocolIds.Dhcp;
        var summary = $"DHCP {TypeName(messageType)} - Transaction ID {Formatting.Hex((int)xid, 8)}";
        if (messageType is 2 or 5 && !yiaddr.Equals(IPAddress.Any)) summary += $" - {yiaddr}";
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Dhcp, "DHCP", o, context.Length, context.Length, summary, fields));
    }

    public static string TypeName(int type) => type switch
    {
        1 => "Discover", 2 => "Offer", 3 => "Request", 4 => "Decline", 5 => "ACK", 6 => "NAK", 7 => "Release", 8 => "Inform",
        _ => "Unknown",
    };
}
