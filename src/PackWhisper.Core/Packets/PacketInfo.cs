using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Packets;

/// <summary>
/// Result of running the dissector chain over a <see cref="RawPacket"/>.
/// </summary>
public sealed class PacketInfo
{
    public required long Number { get; init; }
    public required RawPacket Raw { get; init; }
    public required IReadOnlyList<ProtocolLayer> Layers { get; init; }
    public required PacketFacts Facts { get; init; }

    public DateTimeOffset Timestamp => Raw.Timestamp;

    /// <summary>Filled by connection tracking (B1/B9): relative numbers, analysis notes, connection, domain.</summary>
    public PacketAnalysis Analysis { get; } = new();

    /// <summary>Display name of the highest decoded protocol (e.g. <c>TCP</c>), "Data" when unknown.</summary>
    public string Protocol
    {
        get
        {
            for (var i = Layers.Count - 1; i >= 0; i--)
            {
                if (Layers[i].ProtocolId != ProtocolIds.Data)
                {
                    return Layers[i].DisplayName;
                }
            }

            return Layers.Count > 0 ? Layers[^1].DisplayName : "Data";
        }
    }

    /// <summary>Source shown in the packet list: IP address, else MAC address.</summary>
    public string Source => Facts.SourceAddress?.ToString() ?? Facts.SourceMac ?? "?";

    /// <summary>Destination shown in the packet list: IP address, else MAC address.</summary>
    public string Destination => Facts.DestinationAddress?.ToString() ?? Facts.DestinationMac ?? "?";

    /// <summary>
    /// One-line description: the summary of the highest meaningful layer. For plain TCP
    /// segments the tracker's version with relative seq/ack is used; analysis notes such as
    /// "TCP Retransmission" are prefixed like in Wireshark.
    /// </summary>
    public string Info
    {
        get
        {
            var text = Summary;
            return Analysis.Notes.Count == 0 ? text : "[" + string.Join("] [", Analysis.Notes.Select(PacketAnalysis.English)) + "] " + text;
        }
    }

    /// <summary><see cref="Info"/> without the analysis notes (the UI shows translated notes itself).</summary>
    public string Summary
    {
        get
        {
            if (Analysis.TcpSummary is not null && Layers.Count > 0 && Layers[^1].ProtocolId is ProtocolIds.Tcp or ProtocolIds.Data)
            {
                return Analysis.TcpSummary;
            }

            for (var i = Layers.Count - 1; i >= 0; i--)
            {
                if (Layers[i].ProtocolId != ProtocolIds.Data)
                {
                    return Layers[i].Summary;
                }
            }

            return string.Empty;
        }
    }
}
