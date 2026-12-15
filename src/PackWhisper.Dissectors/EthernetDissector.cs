using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// Ethernet II frame header (Kurose &amp; Ross 6.4.2):
/// destination MAC (6) | source MAC (6) | EtherType (2). EtherType tells which
/// network-layer protocol is inside (0x0800 IPv4, 0x86DD IPv6, 0x0806 ARP).
/// 802.1Q VLAN tags (EtherType 0x8100) are skipped and shown as a field.
/// The preamble and the CRC are removed by the network card, so captures never contain them.
/// </summary>
public sealed class EthernetDissector : IProtocolDissector
{
    private const int HeaderLength = 14;

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ethernet", "Ethernet II", BuiltInDissectors.Version, [ProtocolIds.Ethernet]);

    public bool CanDissect(DissectionContext context) => context.Length >= HeaderLength;

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;
        var o = context.Offset;
        var destination = Formatting.Mac(data[0..]);
        var source = Formatting.Mac(data[6..]);
        var fields = new List<ProtocolField>
        {
            new("eth.dst", destination, o, 6),
            new("eth.src", source, o + 6, 6),
        };

        var typeOffset = 12;
        var etherType = Formatting.U16(data, typeOffset);
        while (etherType is 0x8100 or 0x88A8 && context.Length >= typeOffset + 6)
        {
            var tci = Formatting.U16(data, typeOffset + 2);
            fields.Add(new ProtocolField("eth.vlan", $"VLAN {tci & 0x0FFF}, priority {tci >> 13}", o + typeOffset, 4));
            typeOffset += 4;
            etherType = Formatting.U16(data, typeOffset);
        }

        fields.Add(new ProtocolField("eth.type", $"{Formatting.Hex(etherType, 4)} ({Formatting.EtherTypeName(etherType)})", o + typeOffset, 2));
        var headerLength = typeOffset + 2;

        context.Facts.SourceMac = source;
        context.Facts.DestinationMac = destination;

        var next = etherType switch
        {
            0x0800 => ProtocolIds.Ipv4,
            0x86DD => ProtocolIds.Ipv6,
            0x0806 => ProtocolIds.Arp,
            0x88CC => ProtocolIds.Lldp,
            _ => etherType <= 1500 ? ProtocolIds.Llc : ProtocolIds.Data, // <= 1500: 802.3 length field, LLC header follows
        };

        var layer = new ProtocolLayer(ProtocolIds.Ethernet, "Ethernet II", o, headerLength, context.Length,
            $"{source} → {destination}", fields);
        return new DissectionResult(layer, next, o + headerLength, context.Length - headerLength);
    }
}
