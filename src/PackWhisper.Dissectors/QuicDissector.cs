using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// QUIC detection (RFC 9000, Kurose &amp; Ross 3.8): HTTP/3 runs over QUIC on UDP 443
/// instead of TCP + TLS. Almost everything is encrypted, but the first byte tells long
/// headers (connection setup: Initial, Handshake ...) from short ones (1-RTT data), and
/// long headers carry the version in clear text.
/// </summary>
public sealed class QuicDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.quic", "QUIC", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 5);

    public bool CanDissect(DissectionContext context)
    {
        if (context.Length < 5 || !(context.Facts.SourcePort == 443 || context.Facts.DestinationPort == 443)) return false;
        var first = context.Data[0];
        // Fixed bit (0x40) is always 1 in QUIC v1/v2; version negotiation packets may clear it but carry version 0.
        return (first & 0x40) != 0 || (first >= 0x80 && Formatting.U32(context.Data, 1) == 0);
    }

    public DissectionResult Dissect(DissectionContext context)
    {
        var d = context.Data;
        var o = context.Offset;
        var first = d[0];
        var fields = new List<ProtocolField>
        {
            new("quic.header_form", (first & 0x80) != 0 ? "Long header (1)" : "Short header (0)", o, 1, 0x80),
        };
        string packetType;
        string? version = null;
        string? dcid = null;
        if ((first & 0x80) != 0)
        {
            var raw = Formatting.U32(d, 1);
            version = VersionName(raw);
            packetType = raw == 0 ? "Version Negotiation" : (raw == 0x6b3343cf ? (first >> 4 & 3) switch
            {
                1 => "Initial", 2 => "0-RTT", 3 => "Handshake", _ => "Retry", // QUIC v2 (RFC 9369) reshuffles the types
            } : (first >> 4 & 3) switch { 0 => "Initial", 1 => "0-RTT", 2 => "Handshake", _ => "Retry" });
            fields.Add(new("quic.long.packet_type", packetType, o, 1, 0x30));
            fields.Add(new("quic.version", $"{version} ({Formatting.Hex((int)raw, 8)})", o + 1, 4));
            if (d.Length > 5)
            {
                int dcidLength = d[5];
                if (dcidLength <= 20 && d.Length >= 6 + dcidLength)
                {
                    dcid = Convert.ToHexString(d.Slice(6, dcidLength)).ToLowerInvariant();
                    fields.Add(new("quic.dcid", dcid.Length == 0 ? "(empty)" : dcid, o + 5, 1 + dcidLength));
                }
            }
        }
        else
        {
            packetType = "1-RTT (protected payload)";
            fields.Add(new("quic.short", "Encrypted payload", o, d.Length));
        }

        context.Facts.Messages.Add(new QuicPacketInfo(version, packetType, dcid));
        context.Facts.TopProtocol = ProtocolIds.Quic;
        var summary = version is null ? $"Protected Payload ({packetType})" : $"{packetType}, {version}";
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Quic, "QUIC", o, context.Length, context.Length, summary, fields));
    }

    public static string VersionName(uint version) => version switch
    {
        0x00000001 => "QUIC v1",
        0x6b3343cf => "QUIC v2",
        0x00000000 => "Version Negotiation",
        _ when (version & 0xFFFFFF00) == 0xFF000000 => $"draft-{version & 0xFF}",
        _ when (version & 0x0F0F0F0F) == 0x0A0A0A0A => "GREASE",
        _ => "0x" + version.ToString("x8"),
    };
}
