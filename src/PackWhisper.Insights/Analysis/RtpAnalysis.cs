using System.Buffers.Binary;
using System.Text;

namespace PackWhisper.Insights.Analysis;

/// <summary>One RTP media stream (voice or video over UDP), found by its SSRC and addresses.</summary>
public sealed record RtpStream(
    string Id, string Source, string Destination, int SourcePort, int DestinationPort, long Ssrc, int PayloadType, string Codec,
    long Packets, long Lost, double LostPercent, double JitterMs, double DurationSeconds, bool CanExportAudio, long FirstPacket);

/// <summary>
/// RTP streams in a capture: packet loss from sequence gaps and jitter as in RFC 3550 section 6.4.1. G.711 streams can be
/// written as a WAV file the user saves. RTP has no fixed port, so a stream is accepted only when it looks like one
/// (version 2, at least five packets, mostly consecutive sequence numbers).
/// </summary>
public static class RtpAnalysis
{
    private sealed class Acc
    {
        public string Source = "", Destination = "";
        public int SrcPort, DstPort, Pt;
        public long Ssrc, FirstPacket;
        public readonly List<(long Time100us, ushort Seq, uint Ts, byte[] Payload)> Items = [];
    }

    public static string CodecName(int pt) => pt switch
    {
        0 => "G.711 PCMU", 3 => "GSM", 4 => "G.723", 8 => "G.711 PCMA", 9 => "G.722", 13 => "Comfort noise", 18 => "G.729",
        26 => "JPEG", 31 => "H.261", 32 => "MPEG video", 34 => "H.263", >= 96 and <= 127 => "Dynamic", _ => $"Payload type {pt}",
    };

    private static int ClockRate(int pt) => pt switch { 9 => 8000, 0 or 8 or 3 or 4 or 18 => 8000, 26 or 31 or 32 or 34 => 90000, _ => 8000 };

    private static Dictionary<string, Acc> Collect(AnalysisInput input)
    {
        var map = new Dictionary<string, Acc>();
        foreach (var p in input.Packets)
        {
            var f = p.Facts;
            if (f.Transport != "udp" || f.PayloadOffset is not { } off || f.PayloadLength is not { } len || len < 12) continue;
            if (f.SourcePort is 53 or 5353 or 67 or 68 or 123 or 1900 || f.DestinationPort is 53 or 5353 or 67 or 68 or 123 or 1900) continue;
            if (off + len > p.Raw.Data.Length) continue;
            var d = p.Raw.Data.AsSpan(off, len);
            if ((d[0] >> 6) != 2) continue;
            var csrc = d[0] & 0x0F;
            var extension = (d[0] & 0x10) != 0;
            var header = 12 + 4 * csrc;
            if (extension && len >= header + 4) header += 4 + 4 * BinaryPrimitives.ReadUInt16BigEndian(d[(header + 2)..]);
            if (header >= len) continue;
            var pt = d[1] & 0x7F;
            if (pt is >= 72 and <= 76) continue; // RTCP
            var seq = BinaryPrimitives.ReadUInt16BigEndian(d[2..]);
            var ts = BinaryPrimitives.ReadUInt32BigEndian(d[4..]);
            var ssrc = BinaryPrimitives.ReadUInt32BigEndian(d[8..]);
            var src = p.Source; var dst = p.Destination;
            var key = $"{src}:{f.SourcePort}>{dst}:{f.DestinationPort}#{ssrc:x8}";
            if (!map.TryGetValue(key, out var acc))
                map[key] = acc = new Acc { Source = src, Destination = dst, SrcPort = f.SourcePort ?? 0, DstPort = f.DestinationPort ?? 0, Pt = pt, Ssrc = ssrc, FirstPacket = p.Number };
            acc.Items.Add((p.Timestamp.UtcTicks / 1000, seq, ts, d[header..len].ToArray()));
        }
        return map;
    }

    private static bool LooksLikeRtp(Acc a)
    {
        if (a.Items.Count < 5) return false;
        var consecutive = 0;
        for (var i = 1; i < a.Items.Count; i++) if ((ushort)(a.Items[i].Seq - a.Items[i - 1].Seq) == 1) consecutive++;
        return consecutive >= (a.Items.Count - 1) * 0.8;
    }

    public static IReadOnlyList<RtpStream> Streams(AnalysisInput input) =>
        Collect(input).Where(kv => LooksLikeRtp(kv.Value)).Select(kv => Describe(kv.Key, kv.Value)).OrderBy(s => s.FirstPacket).ToList();

    private static RtpStream Describe(string id, Acc a)
    {
        // Sequence gaps (with wrap-around) give the number of lost packets.
        long expected = 1, extended = 0;
        var baseSeq = a.Items[0].Seq;
        var last = baseSeq;
        long cycles = 0;
        foreach (var item in a.Items.Skip(1))
        {
            if (item.Seq < last && last - item.Seq > 30_000) cycles += 65536;
            last = item.Seq;
            extended = cycles + item.Seq;
        }
        expected = extended - baseSeq + 1;
        var received = a.Items.Select(i => i.Seq).Distinct().Count();
        var lost = Math.Max(0, expected - received);

        // RFC 3550 interarrival jitter, in timestamp units, shown in milliseconds.
        var rate = ClockRate(a.Pt);
        double jitter = 0;
        for (var i = 1; i < a.Items.Count; i++)
        {
            var arrivalDiff = (a.Items[i].Time100us - a.Items[i - 1].Time100us) / 10_000.0 * rate; // 100 µs ticks → seconds * rate
            var tsDiff = unchecked((int)(a.Items[i].Ts - a.Items[i - 1].Ts));
            var d = Math.Abs(arrivalDiff - tsDiff);
            jitter += (d - jitter) / 16.0;
        }

        var duration = (a.Items[^1].Time100us - a.Items[0].Time100us) / 10_000.0;
        return new RtpStream(id, a.Source, a.Destination, a.SrcPort, a.DstPort, a.Ssrc, a.Pt, CodecName(a.Pt), a.Items.Count, lost,
            expected > 0 ? 100.0 * lost / expected : 0, jitter / rate * 1000, duration, a.Pt is 0 or 8, a.FirstPacket);
    }

    /// <summary>The audio of a G.711 stream as a 16-bit mono WAV file (8 kHz), or null for other codecs.</summary>
    public static byte[]? ToWav(AnalysisInput input, string streamId)
    {
        var all = Collect(input);
        if (!all.TryGetValue(streamId, out var a) || !LooksLikeRtp(a) || a.Pt is not (0 or 8)) return null;
        var samples = new List<short>();
        foreach (var item in a.Items.OrderBy(i => i.Seq).DistinctBy(i => i.Seq))
            foreach (var b in item.Payload) samples.Add(a.Pt == 0 ? Ulaw(b) : Alaw(b));
        var data = new byte[samples.Count * 2];
        for (var i = 0; i < samples.Count; i++) BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), samples[i]);
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + data.Length); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(data.Length); w.Write(data);
        }
        return ms.ToArray();
    }

    internal static short Ulaw(byte u)
    {
        u = (byte)~u;
        var t = ((u & 0x0F) << 3) + 0x84;
        t <<= (u & 0x70) >> 4;
        return (short)((u & 0x80) != 0 ? 0x84 - t : t - 0x84);
    }

    internal static short Alaw(byte a)
    {
        a ^= 0x55;
        var t = (a & 0x0F) << 4;
        var seg = (a & 0x70) >> 4;
        t = seg switch { 0 => t + 8, 1 => t + 0x108, _ => (t + 0x108) << (seg - 1) };
        return (short)((a & 0x80) != 0 ? t : -t);
    }
}
