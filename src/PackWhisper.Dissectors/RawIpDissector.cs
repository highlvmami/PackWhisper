using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// "Raw IP" link type has no link header at all. The first 4 bits of an IP header are
/// always the version, so we peek at them and hand over to IPv4 or IPv6.
/// This dissector produces no visible layer of its own.
/// </summary>
public sealed class RawIpDissector : IProtocolDissector
{
    private readonly Ipv4Dissector _v4 = new();
    private readonly Ipv6Dissector _v6 = new();

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.raw-ip", "Raw IP", BuiltInDissectors.Version, [ProtocolIds.RawIp]);

    public bool CanDissect(DissectionContext context) => context.Length >= 1;

    public DissectionResult Dissect(DissectionContext context)
    {
        var version = context.Data[0] >> 4;
        var forwarded = new DissectionContext(context.Frame, context.Offset, context.Length,
            version == 6 ? ProtocolIds.Ipv6 : ProtocolIds.Ipv4, context.PreviousLayers, context.Facts);
        return version == 6 ? _v6.Dissect(forwarded) : _v4.Dissect(forwarded);
    }
}
