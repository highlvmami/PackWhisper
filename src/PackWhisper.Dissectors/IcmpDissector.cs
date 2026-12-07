using System.Net;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// ICMP (RFC 792) and ICMPv6 (RFC 4443), Kurose &amp; Ross 5.6: the network layer's
/// control messages. Ping uses echo request/reply; traceroute relies on "time exceeded"
/// sent by each router whose TTL reaches zero; "destination unreachable" explains failures.
/// Error messages quote the start of the packet that caused them, so we can tell which
/// destination the error was about.
/// </summary>
public sealed class IcmpDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.icmp", "ICMP / ICMPv6", BuiltInDissectors.Version, [ProtocolIds.Icmp, ProtocolIds.Icmpv6]);

    public bool CanDissect(DissectionContext context) => context.Length >= 4;

    public DissectionResult Dissect(DissectionContext context)
    {
        var v6 = context.ProtocolHint == ProtocolIds.Icmpv6;
        var d = context.Data;
        var o = context.Offset;
        int type = d[0], code = d[1];
        var checksum = Formatting.U16(d, 2);
        var (typeName, codeName) = v6 ? NamesV6(type, code) : NamesV4(type, code);
        var name = v6 ? "ICMPv6" : "ICMP";
        var fields = new List<ProtocolField>
        {
            new("icmp.type", $"{type} ({typeName})", o, 1),
            new("icmp.code", codeName is null ? code.ToString() : $"{code} ({codeName})", o + 1, 1),
            new("icmp.checksum", Formatting.Hex(checksum, 4), o + 2, 2),
        };

        int? identifier = null, sequence = null;
        IPAddress? originalDestination = null;
        int? originalProtocol = null;
        var isEcho = v6 ? type is 128 or 129 : type is 0 or 8;
        var isError = v6 ? type is 1 or 2 or 3 or 4 : type is 3 or 11 or 12 or 5;
        var headerLength = 4;
        if (isEcho && context.Length >= 8)
        {
            identifier = Formatting.U16(d, 4);
            sequence = Formatting.U16(d, 6);
            fields.Add(new("icmp.ident", $"{identifier} ({Formatting.Hex(identifier.Value, 4)})", o + 4, 2));
            fields.Add(new("icmp.seq", sequence.Value.ToString(), o + 6, 2));
            headerLength = 8;
        }
        else if (isError && context.Length >= 8)
        {
            headerLength = 8;
            // The quoted original datagram starts after the 4 unused/MTU bytes.
            var quoted = d[8..];
            if (!v6 && quoted.Length >= 20 && quoted[0] >> 4 == 4)
            {
                originalProtocol = quoted[9];
                originalDestination = new IPAddress(quoted.Slice(16, 4));
                fields.Add(new("icmp.original.dst", originalDestination.ToString(), o + 8 + 16, 4));
            }
            else if (v6 && quoted.Length >= 40 && quoted[0] >> 4 == 6)
            {
                originalProtocol = quoted[6];
                originalDestination = new IPAddress(quoted.Slice(24, 16));
                fields.Add(new("icmp.original.dst", originalDestination.ToString(), o + 8 + 24, 16));
            }
        }

        var message = new IcmpMessage(v6, type, code, typeName, codeName, identifier, sequence, originalDestination, originalProtocol);
        context.Facts.Messages.Add(message);
        context.Facts.TopProtocol = context.ProtocolHint;
        var summary = isEcho && identifier is not null
            ? $"{typeName} id={Formatting.Hex(identifier.Value, 4)} seq={sequence} ttl={context.Facts.TimeToLive}"
            : codeName is null ? typeName : $"{typeName} ({codeName})";
        if (originalDestination is not null) summary += $" for {originalDestination}";
        if (context.Length > headerLength) fields.Add(new("icmp.data", $"{context.Length - headerLength} bytes", o + headerLength, context.Length - headerLength));
        return DissectionResult.Final(new ProtocolLayer(context.ProtocolHint, name, o, headerLength, context.Length, summary, fields));
    }

    private static (string, string?) NamesV4(int type, int code) => type switch
    {
        0 => ("Echo (ping) reply", null),
        3 => ("Destination unreachable", code switch
        {
            0 => "Network unreachable", 1 => "Host unreachable", 2 => "Protocol unreachable", 3 => "Port unreachable",
            4 => "Fragmentation needed", 9 or 10 or 13 => "Administratively prohibited", _ => null,
        }),
        5 => ("Redirect", null),
        8 => ("Echo (ping) request", null),
        11 => ("Time-to-live exceeded", code == 0 ? "TTL expired in transit" : "Fragment reassembly time exceeded"),
        12 => ("Parameter problem", null),
        _ => ($"Type {type}", null),
    };

    private static (string, string?) NamesV6(int type, int code) => type switch
    {
        1 => ("Destination unreachable", code switch
        {
            0 => "No route to destination", 1 => "Administratively prohibited", 3 => "Address unreachable", 4 => "Port unreachable", _ => null,
        }),
        2 => ("Packet too big", null),
        3 => ("Time exceeded", code == 0 ? "Hop limit exceeded in transit" : "Fragment reassembly time exceeded"),
        4 => ("Parameter problem", null),
        128 => ("Echo (ping) request", null),
        129 => ("Echo (ping) reply", null),
        133 => ("Router solicitation", null),
        134 => ("Router advertisement", null),
        135 => ("Neighbor solicitation", null),
        136 => ("Neighbor advertisement", null),
        143 => ("Multicast listener report v2", null),
        _ => ($"Type {type}", null),
    };
}
