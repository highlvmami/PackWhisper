using System.Buffers.Binary;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// BSD loopback header (link type NULL/LOOP). The Npcap Loopback Adapter uses it for
/// traffic that never leaves this computer (e.g. 127.0.0.1). It is just a 4-byte
/// address family: 2 = IPv4, 24/28/30 = IPv6 (value differs per OS).
/// </summary>
public sealed class NullLoopbackDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.null", "Loopback", BuiltInDissectors.Version, ["null"]);

    public bool CanDissect(DissectionContext context) => context.Length >= 4;

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;
        // DLT_NULL stores the family in the *capturing host's* byte order; DLT_LOOP in network order.
        // Families are small numbers, so whichever reading is small is the right one.
        var little = BinaryPrimitives.ReadUInt32LittleEndian(data);
        var big = BinaryPrimitives.ReadUInt32BigEndian(data);
        var family = little < 256 ? little : big;
        var next = family switch
        {
            2 => ProtocolIds.Ipv4,
            24 or 28 or 30 => ProtocolIds.Ipv6,
            _ => null,
        };

        var layer = new ProtocolLayer("null", "Loopback", context.Offset, 4, context.Length,
            $"Family: {family} ({next ?? "?"})",
            [new ProtocolField("null.family", $"{family} ({next ?? "?"})", context.Offset, 4)]);
        return new DissectionResult(layer, next, context.Offset + 4, context.Length - 4);
    }
}
