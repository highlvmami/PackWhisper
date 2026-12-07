using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// DNS over UDP (port 53, mDNS 5353, LLMNR 5355) and over TCP (port 53, every message
/// prefixed with a two-byte length, RFC 1035 4.2.2). Query/response matching and
/// timing are done by Core's DNS tracking (B2).
/// </summary>
public sealed class DnsDissector : IProtocolDissector
{
    private static readonly int[] UdpPorts = [53, 5353, 5355];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.dns", "DNS", BuiltInDissectors.Version, [ProtocolIds.UdpPayload, ProtocolIds.TcpPayload], Priority: 10);

    public bool CanDissect(DissectionContext context)
    {
        var facts = context.Facts;
        if (context.Length < 12) return false;
        return context.ProtocolHint == ProtocolIds.UdpPayload
            ? UdpPorts.Contains(facts.SourcePort ?? 0) || UdpPorts.Contains(facts.DestinationPort ?? 0)
            : (facts.SourcePort == 53 || facts.DestinationPort == 53) && context.Length >= 14;
    }

    public DissectionResult Dissect(DissectionContext context)
    {
        var o = context.Offset;
        var data = context.Data;
        var fields = new List<ProtocolField>();
        var start = 0;
        if (context.ProtocolHint == ProtocolIds.TcpPayload)
        {
            var length = Formatting.U16(data, 0);
            fields.Add(new("dns.length", length.ToString(), o, 2));
            start = 2;
            data = data.Slice(2, Math.Min(length, data.Length - 2));
        }

        context.Facts.TopProtocol = ProtocolIds.Dns;
        try
        {
            var message = DnsParser.Parse(data, o + start, fields);
            context.Facts.Messages.Add(message);
            return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Dns, "DNS", o, context.Length, context.Length,
                DnsParser.Summary(message), fields));
        }
        catch (DnsParser.DnsFormatException ex)
        {
            return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Dns, "DNS", o, context.Length, context.Length,
                $"Malformed DNS ({ex.Message})", fields));
        }
    }
}
