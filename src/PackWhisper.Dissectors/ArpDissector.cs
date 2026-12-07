using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// ARP (RFC 826, Kurose &amp; Ross 6.4.1): "Who has 192.168.1.1? Tell 192.168.1.20".
/// A host knows the IP address of its gateway but needs its MAC address to build the
/// Ethernet frame, so it broadcasts a request; the owner answers with a unicast reply.
/// </summary>
public sealed class ArpDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } = new("builtin.arp", "ARP", BuiltInDissectors.Version, [ProtocolIds.Arp]);

    public bool CanDissect(DissectionContext context) => context.Length >= 8;

    public DissectionResult Dissect(DissectionContext context)
    {
        var d = context.Data;
        var o = context.Offset;
        var hardwareType = Formatting.U16(d, 0);
        var protocolType = Formatting.U16(d, 2);
        int hardwareSize = d[4], protocolSize = d[5];
        var operation = Formatting.U16(d, 6);
        var fields = new List<ProtocolField>
        {
            new("arp.hw.type", hardwareType == 1 ? "Ethernet (1)" : hardwareType.ToString(), o, 2),
            new("arp.proto.type", Formatting.Hex(protocolType, 4) + (protocolType == 0x0800 ? " (IPv4)" : ""), o + 2, 2),
            new("arp.hw.size", hardwareSize.ToString(), o + 4, 1),
            new("arp.proto.size", protocolSize.ToString(), o + 5, 1),
            new("arp.opcode", operation switch { 1 => "request (1)", 2 => "reply (2)", _ => operation.ToString() }, o + 6, 2),
        };

        var total = 8 + 2 * hardwareSize + 2 * protocolSize;
        if (hardwareSize != 6 || protocolSize != 4 || context.Length < total)
        {
            return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Arp, "ARP", o, Math.Min(context.Length, 8), context.Length,
                $"ARP opcode {operation}", fields));
        }

        var senderMac = Formatting.Mac(d[8..]);
        var senderIp = Formatting.Ip(d, 14, 4);
        var targetMac = Formatting.Mac(d[18..]);
        var targetIp = Formatting.Ip(d, 24, 4);
        fields.Add(new("arp.src.hw_mac", senderMac, o + 8, 6));
        fields.Add(new("arp.src.proto_ipv4", senderIp.ToString(), o + 14, 4));
        fields.Add(new("arp.dst.hw_mac", targetMac, o + 18, 6));
        fields.Add(new("arp.dst.proto_ipv4", targetIp.ToString(), o + 24, 4));

        var message = new ArpMessage(operation, senderMac, senderIp, targetMac, targetIp);
        context.Facts.Messages.Add(message);
        context.Facts.SourceAddress ??= senderIp;
        context.Facts.DestinationAddress ??= targetIp;
        context.Facts.TopProtocol = ProtocolIds.Arp;

        var summary = operation switch
        {
            1 when message.IsGratuitous => $"Gratuitous ARP for {senderIp}",
            1 => $"Who has {targetIp}? Tell {senderIp}",
            2 => $"{senderIp} is at {senderMac}",
            _ => $"ARP opcode {operation}",
        };
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Arp, "ARP", o, total, total, summary, fields));
    }
}
