using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// IPv4 header (RFC 791, Kurose &amp; Ross 4.3.1). Minimum 20 bytes, IHL (header length
/// in 32-bit words) allows up to 60 bytes with options. Key fields for learning:
/// TTL (decremented by each router, basis of traceroute), Protocol (which transport
/// protocol is inside) and the fragmentation fields (flags + fragment offset).
/// </summary>
public sealed class Ipv4Dissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ipv4", "IPv4", BuiltInDissectors.Version, [ProtocolIds.Ipv4]);

    public bool CanDissect(DissectionContext context) =>
        context.Length >= 20 && context.Data[0] >> 4 == 4;

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;
        var o = context.Offset;
        var ihl = (data[0] & 0x0F) * 4;
        var dscp = data[1] >> 2;
        var ecn = data[1] & 0x03;
        var totalLength = Formatting.U16(data, 2);
        var identification = Formatting.U16(data, 4);
        var flagsFragment = Formatting.U16(data, 6);
        var dontFragment = (flagsFragment & 0x4000) != 0;
        var moreFragments = (flagsFragment & 0x2000) != 0;
        var fragmentOffset = (flagsFragment & 0x1FFF) * 8;
        var ttl = data[8];
        var protocol = data[9];
        var checksum = Formatting.U16(data, 10);
        var source = Formatting.Ip(data, 12, 4);
        var destination = Formatting.Ip(data, 16, 4);

        var flagNames = new List<string>();
        if (dontFragment) flagNames.Add("DF");
        if (moreFragments) flagNames.Add("MF");

        var fields = new List<ProtocolField>
        {
            new("ip.version", "4", o, 1, 0xF0),
            new("ip.hdr_len", $"{ihl} bytes", o, 1, 0x0F),
            new("ip.dsfield", $"DSCP {dscp}, ECN {ecn}", o + 1, 1),
            new("ip.len", totalLength.ToString(), o + 2, 2),
            new("ip.id", $"{Formatting.Hex(identification, 4)} ({identification})", o + 4, 2),
            new("ip.flags", flagNames.Count == 0 ? "<none>" : string.Join(", ", flagNames), o + 6, 1, 0xE0),
            new("ip.frag_offset", fragmentOffset.ToString(), o + 6, 2, 0x1FFF),
            new("ip.ttl", ttl.ToString(), o + 8, 1),
            new("ip.proto", $"{protocol} ({Formatting.IpProtocolName(protocol)})", o + 9, 1),
            new("ip.checksum", Formatting.Hex(checksum, 4), o + 10, 2),
            new("ip.src", source.ToString(), o + 12, 4),
            new("ip.dst", destination.ToString(), o + 16, 4),
        };

        if (ihl > 20 && ihl <= context.Length)
        {
            fields.Add(new ProtocolField("ip.options", $"{ihl - 20} bytes", o + 20, ihl - 20));
        }

        var facts = context.Facts;
        facts.IpVersion = 4;
        facts.SourceAddress = source;
        facts.DestinationAddress = destination;
        facts.TimeToLive = ttl;
        facts.IpProtocolNumber = protocol;

        var summary = $"{source} → {destination}, TTL {ttl}";
        // Malformed IHL or a header cut off by snaplen: show what we have, stop the chain.
        if (ihl < 20 || ihl > context.Length)
        {
            return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Ipv4, "IPv4", o, Math.Min(20, context.Length),
                context.Length, summary + " [bad header length]", fields));
        }

        // Ethernet pads short frames to 60 bytes: trust the IP total length, not the frame length.
        var payloadLength = Math.Clamp(totalLength - ihl, 0, context.Length - ihl);
        var layerLength = ihl + payloadLength;
        var layer = new ProtocolLayer(ProtocolIds.Ipv4, "IPv4", o, ihl, layerLength, summary, fields);

        // Only the first fragment carries the transport header.
        var next = fragmentOffset == 0 ? Formatting.IpProtocolId(protocol) ?? ProtocolIds.Data : ProtocolIds.Data;
        return new DissectionResult(layer, next, o + ihl, payloadLength);
    }
}
