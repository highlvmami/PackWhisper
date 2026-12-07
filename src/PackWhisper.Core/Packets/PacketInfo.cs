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

    /// <summary>One-line description: the summary of the highest meaningful layer.</summary>
    public string Info
    {
        get
        {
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
