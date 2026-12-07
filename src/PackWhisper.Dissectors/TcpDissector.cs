using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// TCP segment header (RFC 9293, Kurose &amp; Ross 3.5.2).
/// Sequence number = byte offset of the first payload byte in the sender's stream;
/// acknowledgment number = next byte the receiver expects (cumulative ACK);
/// window = receive window for flow control. The SYN, ACK, FIN and RST flags drive the
/// connection state machine (three-way handshake SYN → SYN-ACK → ACK).
///
/// Sequence numbers shown here are raw (absolute). Relative numbers ("seq=0" in the
/// textbook figures) need per-connection state and are added by connection tracking (B1).
/// </summary>
public sealed class TcpDissector : IProtocolDissector
{
    private const int MinHeaderLength = 20;

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.tcp", "TCP", BuiltInDissectors.Version, [ProtocolIds.Tcp]);

    public bool CanDissect(DissectionContext context) => context.Length >= MinHeaderLength;

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;
        var o = context.Offset;
        var sourcePort = Formatting.U16(data, 0);
        var destinationPort = Formatting.U16(data, 2);
        var sequence = Formatting.U32(data, 4);
        var acknowledgment = Formatting.U32(data, 8);
        var dataOffset = (data[12] >> 4) * 4;
        var flags = (TcpFlags)(((data[12] & 0x01) << 8) | data[13]);
        var window = Formatting.U16(data, 14);
        var checksum = Formatting.U16(data, 16);
        var urgent = Formatting.U16(data, 18);

        var fields = new List<ProtocolField>
        {
            new("tcp.srcport", sourcePort.ToString(), o, 2),
            new("tcp.dstport", destinationPort.ToString(), o + 2, 2),
            new("tcp.seq_raw", sequence.ToString(), o + 4, 4),
            new("tcp.ack_raw", flags.HasFlag(TcpFlags.Ack) ? acknowledgment.ToString() : $"{acknowledgment} (ACK not set)", o + 8, 4),
            new("tcp.hdr_len", $"{dataOffset} bytes", o + 12, 1, 0xF0),
            new("tcp.flags", $"{Formatting.Hex((int)flags, 3)} ({TcpFlagsFormatter.Format(flags)})", o + 12, 2, 0x01FF,
                FlagChildren(flags, o + 12)),
            new("tcp.window_size_value", window.ToString(), o + 14, 2),
            new("tcp.checksum", Formatting.Hex(checksum, 4), o + 16, 2),
            new("tcp.urgent_pointer", urgent.ToString(), o + 18, 2),
        };

        var facts = context.Facts;
        facts.Transport = ProtocolIds.Tcp;
        facts.SourcePort = sourcePort;
        facts.DestinationPort = destinationPort;
        facts.TcpFlags = flags;
        facts.TcpSequenceNumber = sequence;
        facts.TcpAcknowledgmentNumber = flags.HasFlag(TcpFlags.Ack) ? acknowledgment : null;
        facts.TcpWindow = window;

        if (dataOffset < MinHeaderLength || dataOffset > context.Length)
        {
            facts.PayloadLength = 0;
            return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Tcp, "TCP", o, Math.Min(MinHeaderLength, context.Length),
                context.Length, Summary(sourcePort, destinationPort, flags, sequence, acknowledgment, window, 0) + " [bad header length]",
                fields));
        }

        if (dataOffset > MinHeaderLength)
        {
            fields.Add(ParseOptions(data[MinHeaderLength..dataOffset], o + MinHeaderLength, facts));
        }

        var payloadLength = context.Length - dataOffset;
        facts.PayloadLength = payloadLength;
        facts.PayloadOffset = o + dataOffset;

        var layer = new ProtocolLayer(ProtocolIds.Tcp, "TCP", o, dataOffset, context.Length,
            Summary(sourcePort, destinationPort, flags, sequence, acknowledgment, window, payloadLength), fields);

        // TLS, HTTP, DNS-over-TCP ... claim "tcp.payload" by port and content; otherwise it is shown as Data.
        return payloadLength > 0
            ? new DissectionResult(layer, ProtocolIds.TcpPayload, o + dataOffset, payloadLength)
            : DissectionResult.Final(layer);
    }

    /// <summary>Wireshark-like one-liner: <c>52344 → 443 [SYN] Seq=… Win=64240 Len=0</c>.</summary>
    private static string Summary(int sourcePort, int destinationPort, TcpFlags flags, uint seq, uint ack, int window, int length)
    {
        var text = $"{sourcePort} → {destinationPort} [{TcpFlagsFormatter.Format(flags)}] Seq={seq}";
        if (flags.HasFlag(TcpFlags.Ack)) text += $" Ack={ack}";
        return text + $" Win={window} Len={length}";
    }

    private static IReadOnlyList<ProtocolField> FlagChildren(TcpFlags flags, int offset)
    {
        (TcpFlags Flag, string Key, ulong Mask)[] bits =
        [
            (TcpFlags.Ns, "tcp.flags.ns", 0x100), (TcpFlags.Cwr, "tcp.flags.cwr", 0x080),
            (TcpFlags.Ece, "tcp.flags.ece", 0x040), (TcpFlags.Urg, "tcp.flags.urg", 0x020),
            (TcpFlags.Ack, "tcp.flags.ack", 0x010), (TcpFlags.Psh, "tcp.flags.push", 0x008),
            (TcpFlags.Rst, "tcp.flags.reset", 0x004), (TcpFlags.Syn, "tcp.flags.syn", 0x002),
            (TcpFlags.Fin, "tcp.flags.fin", 0x001),
        ];
        return bits.Select(b => new ProtocolField(b.Key, flags.HasFlag(b.Flag) ? "1" : "0", offset, 2, b.Mask)).ToArray();
    }

    /// <summary>
    /// TCP options (RFC 9293 3.2): kind, length, value. The interesting ones for learning are
    /// MSS (max segment size, only in SYN), Window Scale (multiplies the 16-bit window),
    /// SACK-permitted / SACK blocks (selective acknowledgment) and Timestamps (RTT measurement).
    /// </summary>
    private static ProtocolField ParseOptions(ReadOnlySpan<byte> options, int absoluteOffset, PacketFacts facts)
    {
        var children = new List<ProtocolField>();
        var i = 0;
        while (i < options.Length)
        {
            var kind = options[i];
            if (kind == 0) { children.Add(new("tcp.option.eol", "End of Option List", absoluteOffset + i, 1)); break; }
            if (kind == 1) { children.Add(new("tcp.option.nop", "No-Operation", absoluteOffset + i, 1)); i++; continue; }
            if (i + 1 >= options.Length) break;
            var length = options[i + 1];
            if (length < 2 || i + length > options.Length) break; // malformed

            var value = options.Slice(i + 2, length - 2);
            var start = absoluteOffset + i;
            switch (kind)
            {
                case 2 when value.Length == 2:
                    var mss = Formatting.U16(value, 0);
                    facts.TcpMss = mss;
                    children.Add(new("tcp.option.mss", $"MSS {mss}", start, length));
                    break;
                case 3 when value.Length == 1:
                    facts.TcpWindowScale = value[0];
                    children.Add(new("tcp.option.wscale", $"Window scale {value[0]} (×{1 << Math.Min((int)value[0], 14)})", start, length));
                    break;
                case 4:
                    children.Add(new("tcp.option.sack_perm", "SACK permitted", start, length));
                    break;
                case 5:
                    var blocks = new List<string>();
                    for (var b = 0; b + 8 <= value.Length; b += 8)
                    {
                        blocks.Add($"{Formatting.U32(value, b)}-{Formatting.U32(value, b + 4)}");
                    }
                    children.Add(new("tcp.option.sack", "SACK " + string.Join(", ", blocks), start, length));
                    break;
                case 8 when value.Length == 8:
                    children.Add(new("tcp.option.timestamp", $"TSval {Formatting.U32(value, 0)}, TSecr {Formatting.U32(value, 4)}", start, length));
                    break;
                default:
                    children.Add(new("tcp.option.unknown", $"Kind {kind}, {length} bytes", start, length));
                    break;
            }

            i += length;
        }

        return new ProtocolField("tcp.options", $"{options.Length} bytes", absoluteOffset, options.Length, null, children);
    }
}
