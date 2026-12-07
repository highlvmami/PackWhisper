using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// UDP header (RFC 768, Kurose &amp; Ross 3.3): just 8 bytes — source port, destination
/// port, length, checksum. No connection, no ordering, no retransmission: that is
/// why DNS, QUIC and real-time media like it.
/// </summary>
public sealed class UdpDissector : IProtocolDissector
{
    private const int HeaderLength = 8;

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.udp", "UDP", BuiltInDissectors.Version, [ProtocolIds.Udp]);

    public bool CanDissect(DissectionContext context) => context.Length >= HeaderLength;

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;
        var o = context.Offset;
        var sourcePort = Formatting.U16(data, 0);
        var destinationPort = Formatting.U16(data, 2);
        var length = Formatting.U16(data, 4);
        var checksum = Formatting.U16(data, 6);

        var payloadLength = Math.Clamp(length - HeaderLength, 0, context.Length - HeaderLength);
        var facts = context.Facts;
        facts.Transport = ProtocolIds.Udp;
        facts.SourcePort = sourcePort;
        facts.DestinationPort = destinationPort;
        facts.PayloadLength = payloadLength;
        facts.PayloadOffset = o + HeaderLength;

        var fields = new List<ProtocolField>
        {
            new("udp.srcport", sourcePort.ToString(), o, 2),
            new("udp.dstport", destinationPort.ToString(), o + 2, 2),
            new("udp.length", length.ToString(), o + 4, 2),
            new("udp.checksum", checksum == 0 ? "0x0000 (not used)" : Formatting.Hex(checksum, 4), o + 6, 2),
        };

        var layer = new ProtocolLayer(ProtocolIds.Udp, "UDP", o, HeaderLength, HeaderLength + payloadLength,
            $"{sourcePort} → {destinationPort} Len={payloadLength}", fields);

        // DNS, DHCP, QUIC ... claim "udp.payload" by port and content; otherwise it is shown as Data.
        return payloadLength > 0
            ? new DissectionResult(layer, ProtocolIds.UdpPayload, o + HeaderLength, payloadLength)
            : DissectionResult.Final(layer);
    }
}
