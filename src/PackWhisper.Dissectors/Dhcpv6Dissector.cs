using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// DHCPv6 (RFC 8415): how a computer gets an IPv6 address or prefix from a server. Clients use UDP port 546,
/// servers and relays 547. Messages are Solicit, Advertise, Request, Reply and a few more, followed by options.
/// </summary>
public sealed class Dhcpv6Dissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.dhcpv6", "DHCPv6", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 10);

    public bool CanDissect(DissectionContext context) =>
        context.Length >= 4 && (context.Facts.SourcePort is 546 or 547) && (context.Facts.DestinationPort is 546 or 547);

    public static string MessageName(int type) => type switch
    {
        1 => "Solicit", 2 => "Advertise", 3 => "Request", 4 => "Confirm", 5 => "Renew", 6 => "Rebind", 7 => "Reply",
        8 => "Release", 9 => "Decline", 10 => "Reconfigure", 11 => "Information-request", 12 => "Relay-forward", 13 => "Relay-reply",
        _ => "Unknown",
    };

    public static string OptionName(int code) => code switch
    {
        1 => "Client Identifier", 2 => "Server Identifier", 3 => "IA_NA", 4 => "IA_TA", 5 => "IA Address", 6 => "Option Request",
        7 => "Preference", 8 => "Elapsed Time", 12 => "Server Unicast", 13 => "Status Code", 14 => "Rapid Commit",
        23 => "DNS Servers", 24 => "Domain Search List", 25 => "IA_PD", 26 => "IA Prefix", 39 => "Client FQDN",
        _ => $"Option {code}",
    };

    public DissectionResult Dissect(DissectionContext context)
    {
        var d = context.Data;
        var o = context.Offset;
        int type = d[0];
        var fields = new List<ProtocolField> { new("dhcpv6.type", $"{MessageName(type)} ({type})", o, 1) };
        var p = 1;
        if (type is 12 or 13)
        {
            // Relay messages: hop count, link address and peer address instead of a transaction id.
            fields.Add(new("dhcpv6.hops", d.Length > 1 ? d[1].ToString() : "?", o + 1, 1));
            p = Math.Min(d.Length, 34);
        }
        else if (d.Length >= 4)
        {
            fields.Add(new("dhcpv6.id", "0x" + Convert.ToHexString(d.Slice(1, 3).ToArray()).ToLowerInvariant(), o + 1, 3));
            p = 4;
        }

        var options = new List<string>();
        while (p + 4 <= d.Length)
        {
            int code = Formatting.U16(d, p);
            int len = Formatting.U16(d, p + 2);
            if (p + 4 + len > d.Length) break;
            var name = OptionName(code);
            options.Add(name);
            fields.Add(new($"dhcpv6.option.{code}", $"{name} ({len} bytes)", o + p, 4 + len));
            if (code == 39 && len > 1) fields.Add(new("dhcpv6.fqdn", Encoding.ASCII.GetString(d.Slice(p + 5, len - 1)), o + p + 5, len - 1));
            p += 4 + len;
        }

        context.Facts.TopProtocol = ProtocolIds.Dhcpv6;
        var summary = $"DHCPv6 {MessageName(type)}" + (options.Count > 0 ? $" ({string.Join(", ", options.Take(4))}{(options.Count > 4 ? ", ..." : "")})" : "");
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Dhcpv6, "DHCPv6", o, context.Length, context.Length, summary, fields));
    }
}
