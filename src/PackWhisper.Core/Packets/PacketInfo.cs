using System.Collections.Concurrent;
using System.Net;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Packets;

/// <summary>
/// Result of running the dissector chain over a <see cref="RawPacket"/>.
/// </summary>
public sealed class PacketInfo
{
    public required long Number { get; init; }
    public required RawPacket Raw { get; init; }
    private IReadOnlyList<ProtocolLayer> _layers = Array.Empty<ProtocolLayer>();

    /// <summary>
    /// Decoded layers. Once the packet is stored, the field trees are dropped to keep memory small
    /// (<see cref="FieldsDropped"/>); layer names, offsets and summaries stay. Use
    /// <c>PacketStore.LayersOf</c> to get the full tree again.
    /// </summary>
    public required IReadOnlyList<ProtocolLayer> Layers { get => _layers; init => _layers = value; }

    public bool FieldsDropped { get; private set; }

    /// <summary>
    /// Shrinks the packet for long-term storage: layers lose their field trees and every summary except
    /// the one shown in the list (decoded again on demand), and repeated strings and addresses are shared.
    /// </summary>
    public void DropFields()
    {
        if (FieldsDropped) return;
        var shown = -1;
        for (var i = _layers.Count - 1; i >= 0; i--)
        {
            if (_layers[i].ProtocolId != ProtocolIds.Data) { shown = i; break; }
        }

        var slim = new ProtocolLayer[_layers.Count];
        for (var i = 0; i < slim.Length; i++)
        {
            var l = _layers[i];
            slim[i] = l with { Fields = Array.Empty<ProtocolField>(), Summary = i == shown || i == slim.Length - 1 ? l.Summary : string.Empty };
        }

        _layers = slim;
        Facts.SourceMac = Pool.Share(Facts.SourceMac);
        Facts.DestinationMac = Pool.Share(Facts.DestinationMac);
        Facts.Transport = Pool.Share(Facts.Transport);
        Facts.SourceAddress = Pool.Share(Facts.SourceAddress);
        Facts.DestinationAddress = Pool.Share(Facts.DestinationAddress);
        Analysis.ConnectionKey = Pool.Share(Analysis.ConnectionKey);
        Analysis.Domain = Pool.Share(Analysis.Domain);
        FieldsDropped = true;
    }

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

/// <summary>Shares equal strings and addresses between stored packets (a capture repeats the same few hundred values).</summary>
internal static class Pool
{
    private const int Limit = 20_000;
    private static readonly ConcurrentDictionary<string, string> Strings = new();
    private static readonly ConcurrentDictionary<IPAddress, IPAddress> Addresses = new();

    public static string? Share(string? value)
    {
        if (value is null) return null;
        if (Strings.TryGetValue(value, out var known)) return known;
        if (Strings.Count >= Limit) Strings.Clear();
        Strings[value] = value;
        return value;
    }

    public static IPAddress? Share(IPAddress? value)
    {
        if (value is null) return null;
        if (Addresses.TryGetValue(value, out var known)) return known;
        if (Addresses.Count >= Limit) Addresses.Clear();
        Addresses[value] = value;
        return value;
    }
}
