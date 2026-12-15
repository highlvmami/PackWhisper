using PackWhisper.Core.Packets;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Dissection;

/// <summary>
/// Runs the dissector chain ("packet onion", outside → inside):
/// link layer → network layer → transport layer → application layer.
///
/// Each dissector decodes its own header and announces which protocol follows
/// (e.g. Ethernet's EtherType 0x0800 → IPv4, IPv4's protocol 6 → TCP). The pipeline
/// then looks for a dissector that claims that protocol. This mirrors the
/// encapsulation/demultiplexing idea from Kurose &amp; Ross, chapter 1.5.
/// </summary>
public sealed class DissectionPipeline
{
    private const int MaxDepth = 16;
    private readonly Dictionary<string, IProtocolDissector[]> _byProtocol;
    private readonly IProtocolDissector[] _all;
    private readonly Action<IProtocolDissector, Exception>? _onDissectorError;

    /// <param name="dissectors">Enabled dissectors (built-in and plugins).</param>
    /// <param name="onDissectorError">Called when a dissector throws (bug in a plugin). The packet is still shown.</param>
    public DissectionPipeline(IEnumerable<IProtocolDissector> dissectors,
        Action<IProtocolDissector, Exception>? onDissectorError = null)
    {
        _all = dissectors.OrderByDescending(d => d.Descriptor.Priority).ToArray();
        _byProtocol = _all
            .SelectMany(d => d.Descriptor.Protocols.Select(p => (Protocol: p, Dissector: d)))
            .GroupBy(x => x.Protocol, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Dissector).ToArray(), StringComparer.Ordinal);
        _onDissectorError = onDissectorError;
    }

    public IReadOnlyList<IProtocolDissector> Dissectors => _all;

    /// <summary>Maps a link-layer type to the first protocol id of the chain.</summary>
    public static string StartProtocol(LinkType linkType) => linkType switch
    {
        LinkType.Ethernet => ProtocolIds.Ethernet,
        LinkType.Null or LinkType.Loop => "null",
        LinkType.Raw => ProtocolIds.RawIp,
        LinkType.Ipv4 => ProtocolIds.Ipv4,
        LinkType.Ipv6 => ProtocolIds.Ipv6,
        LinkType.LinuxSll => ProtocolIds.LinuxCooked,
        LinkType.Ieee80211 => ProtocolIds.Ieee80211,
        LinkType.Radiotap => ProtocolIds.Radiotap,
        LinkType.BluetoothHciH4 => ProtocolIds.BluetoothHci,
        LinkType.UsbLinux or LinkType.UsbLinuxMmapped => ProtocolIds.Usb,
        _ => ProtocolIds.Data,
    };

    public PacketInfo Decode(RawPacket raw, long number)
    {
        var facts = new PacketFacts();
        var layers = new List<ProtocolLayer>(6);
        var frame = new ReadOnlyMemory<byte>(raw.Data);

        string? protocol = StartProtocol(raw.LinkType);
        var offset = 0;
        var length = raw.Data.Length;

        for (var depth = 0; depth < MaxDepth && protocol is not null && length > 0; depth++)
        {
            var context = new DissectionContext(frame, offset, length, protocol, layers, facts);
            var dissector = Find(context);
            if (dissector is null)
            {
                break;
            }

            DissectionResult result;
            try
            {
                result = dissector.Dissect(context);
            }
            catch (Exception ex)
            {
                _onDissectorError?.Invoke(dissector, ex);
                layers.Add(new ProtocolLayer("malformed", $"[{dissector.Descriptor.Name}: malformed]", offset, length,
                    length, ex.GetType().Name, Array.Empty<ProtocolField>()));
                protocol = null;
                length = 0;
                break;
            }

            layers.Add(result.Layer);
            protocol = result.NextProtocol;
            if (protocol is null)
            {
                offset = result.Layer.Offset + result.Layer.TotalLength;
                length = 0;
                break;
            }

            // Guard against buggy plugins pointing outside the frame or going backwards.
            if (result.NextOffset < offset || result.NextOffset > raw.Data.Length)
            {
                length = 0;
                break;
            }

            offset = result.NextOffset;
            length = Math.Clamp(result.NextLength, 0, raw.Data.Length - offset);
        }

        if (length > 0)
        {
            // Nothing understood the remaining bytes: show them as an "unknown protocol" layer.
            layers.Add(new ProtocolLayer(ProtocolIds.Data, "Data", offset, length, length,
                $"{length} bytes", [new ProtocolField("data.bytes", $"{length} bytes", offset, length)]));
        }

        facts.TopProtocol ??= layers.LastOrDefault(l => l.ProtocolId != ProtocolIds.Data)?.ProtocolId;
        return new PacketInfo { Number = number, Raw = raw, Layers = layers, Facts = facts };
    }

    private IProtocolDissector? Find(DissectionContext context)
    {
        if (!_byProtocol.TryGetValue(context.ProtocolHint, out var candidates))
        {
            return null;
        }

        foreach (var candidate in candidates)
        {
            try
            {
                if (candidate.CanDissect(context))
                {
                    return candidate;
                }
            }
            catch (Exception ex)
            {
                _onDissectorError?.Invoke(candidate, ex);
            }
        }

        return null;
    }
}
