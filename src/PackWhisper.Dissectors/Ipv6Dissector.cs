using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// IPv6 header (RFC 8200, Kurose &amp; Ross 4.3.4). Fixed 40 bytes — simpler than IPv4:
/// no header checksum, no in-network fragmentation, no options in the base header.
/// Optional features are chained as extension headers via the Next Header field;
/// we walk the common ones (hop-by-hop, routing, fragment, destination options, AH)
/// to find the transport protocol (A7).
/// </summary>
public sealed class Ipv6Dissector : IProtocolDissector
{
    private const int BaseHeaderLength = 40;

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ipv6", "IPv6", BuiltInDissectors.Version, [ProtocolIds.Ipv6]);

    public bool CanDissect(DissectionContext context) =>
        context.Length >= BaseHeaderLength && context.Data[0] >> 4 == 6;

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;
        var o = context.Offset;
        var first = Formatting.U32(data, 0);
        var trafficClass = (int)((first >> 20) & 0xFF);
        var flowLabel = (int)(first & 0xFFFFF);
        var payloadLength = Formatting.U16(data, 4);
        int nextHeader = data[6];
        var hopLimit = data[7];
        var source = Formatting.Ip(data, 8, 16);
        var destination = Formatting.Ip(data, 24, 16);

        var fields = new List<ProtocolField>
        {
            new("ipv6.version", "6", o, 1, 0xF0),
            new("ipv6.tclass", Formatting.Hex(trafficClass, 2), o, 2, 0x0FF0),
            new("ipv6.flow", Formatting.Hex(flowLabel, 5), o + 1, 3, 0x0FFFFF),
            new("ipv6.plen", payloadLength.ToString(), o + 4, 2),
            new("ipv6.nxt", $"{nextHeader} ({Formatting.IpProtocolName(nextHeader)})", o + 6, 1),
            new("ipv6.hlim", hopLimit.ToString(), o + 7, 1),
            new("ipv6.src", source.ToString(), o + 8, 16),
            new("ipv6.dst", destination.ToString(), o + 24, 16),
        };

        // Walk extension headers. Each one starts with (next header, length).
        var headerLength = BaseHeaderLength;
        var isLaterFragment = false;
        while (IsExtensionHeader(nextHeader) && headerLength + 8 <= context.Length)
        {
            var extNext = data[headerLength];
            int extLength = nextHeader switch
            {
                44 => 8,                                   // Fragment header: fixed 8 bytes
                51 => (data[headerLength + 1] + 2) * 4,    // AH: length in 4-byte units minus 2
                _ => (data[headerLength + 1] + 1) * 8,     // others: 8-byte units, not counting the first 8
            };
            if (nextHeader == 44)
            {
                isLaterFragment = (Formatting.U16(data, headerLength + 2) >> 3) != 0;
            }

            fields.Add(new ProtocolField("ipv6.ext", $"{Formatting.IpProtocolName(nextHeader)}, {extLength} bytes",
                o + headerLength, Math.Min(extLength, context.Length - headerLength)));
            headerLength += extLength;
            nextHeader = extNext;
            if (headerLength > context.Length) break;
        }

        var facts = context.Facts;
        facts.IpVersion = 6;
        facts.SourceAddress = source;
        facts.DestinationAddress = destination;
        facts.TimeToLive = hopLimit;
        facts.IpProtocolNumber = nextHeader;

        var summary = $"{source} → {destination}, Hop limit {hopLimit}";
        if (headerLength > context.Length)
        {
            return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Ipv6, "IPv6", o, context.Length, context.Length,
                summary + " [truncated]", fields));
        }

        var available = Math.Clamp(BaseHeaderLength + payloadLength - headerLength, 0, context.Length - headerLength);
        var layer = new ProtocolLayer(ProtocolIds.Ipv6, "IPv6", o, headerLength, headerLength + available, summary, fields);
        var next = isLaterFragment ? ProtocolIds.Data : Formatting.IpProtocolId(nextHeader) ?? (nextHeader == 59 ? null : ProtocolIds.Data);
        return new DissectionResult(layer, next, o + headerLength, available);
    }

    private static bool IsExtensionHeader(int nextHeader) => nextHeader is 0 or 43 or 44 or 51 or 60;
}
