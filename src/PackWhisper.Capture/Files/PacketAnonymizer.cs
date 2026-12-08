using System.Buffers.Binary;
using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

/// <summary>What to remove when a capture is anonymised (M3).</summary>
/// <param name="RemovePayload">Zero the application data (the bytes after the TCP/UDP header). On by default.</param>
/// <param name="ScrubDnsNames">When the payload is kept, replace DNS host names with same-length pseudonyms and clear unknown record data.</param>
/// <param name="NormalizeTime">Move the first packet to 2000-01-01 and keep the spacing between packets.</param>
public sealed record AnonymizeOptions(bool RemovePayload = true, bool ScrubDnsNames = true, bool NormalizeTime = true);

public sealed record AnonymizeReport(int Packets, int Skipped, int IpAddresses, int MacAddresses, int DnsNames);

/// <summary>
/// Rewrites packets so a capture can be shared (M3).
///
/// Every IP and MAC address gets a stable pseudonym (same address, same pseudonym, within one run).
/// Private addresses map to private ranges and public ones to public ranges, so a reader can still
/// tell a LAN host from an internet host. Checksums are recomputed so the file still opens cleanly
/// in Wireshark. Packet comments (notes) are never copied. Anything that is not understood is
/// cleared rather than kept, so a mistake leaks nothing.
/// </summary>
public sealed class PacketAnonymizer
{
    private readonly AnonymizeOptions _options;
    private readonly Dictionary<string, byte[]> _ip4 = new();
    private readonly Dictionary<string, byte[]> _ip6 = new();
    private readonly Dictionary<string, byte[]> _macs = new();
    private readonly Dictionary<string, string> _labels = new(StringComparer.OrdinalIgnoreCase);
    private readonly byte[] _salt = new byte[8];
    private int _private4, _public4, _linkLocal6, _private6, _public6, _mac, _packets, _skipped;
    private DateTimeOffset? _first;
    private static readonly DateTimeOffset Epoch2000 = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly HashSet<string> KeptLabels = new(StringComparer.OrdinalIgnoreCase) { "arpa", "in-addr", "ip6", "local", "_tcp", "_udp" };

    public PacketAnonymizer(AnonymizeOptions options)
    {
        _options = options;
        System.Security.Cryptography.RandomNumberGenerator.Fill(_salt);
    }

    /// <summary>A few original-to-pseudonym pairs so the user can see what the file will look like.</summary>
    public IReadOnlyList<(string Kind, string From, string To)> Examples(int perKind = 4)
    {
        static string Ip4(byte[] b) => string.Join('.', b);
        static string Hex(byte[] b, string sep) => string.Join(sep, b.Select(x => x.ToString("x2")));
        var list = new List<(string, string, string)>();
        list.AddRange(_ip4.Take(perKind).Select(kv => ("ip", Ip4(Convert.FromHexString(kv.Key)), Ip4(kv.Value))));
        list.AddRange(_ip6.Take(perKind).Select(kv => ("ip", new System.Net.IPAddress(Convert.FromHexString(kv.Key)).ToString(), new System.Net.IPAddress(kv.Value).ToString())));
        list.AddRange(_macs.Take(perKind).Select(kv => ("mac", Hex(Convert.FromHexString(kv.Key), ":"), Hex(kv.Value, ":"))));
        list.AddRange(_labels.Take(perKind).Select(kv => ("dns", kv.Key, kv.Value)));
        return list;
    }

    public AnonymizeReport Report => new(_packets, _skipped, _ip4.Count + _ip6.Count, _macs.Count, _labels.Count);

    /// <returns>The rewritten packet, or null when the link type is not supported (the packet is left out).</returns>
    public RawPacket? Apply(RawPacket packet)
    {
        var data = (byte[])packet.Data.Clone();
        if (!Process(data, packet.LinkType))
        {
            _skipped++;
            return null;
        }

        _packets++;
        var time = packet.Timestamp;
        if (_options.NormalizeTime)
        {
            _first ??= packet.Timestamp;
            time = Epoch2000 + (packet.Timestamp - _first.Value);
        }

        return new RawPacket(time, packet.LinkType, data, packet.OriginalLength, null);
    }

    // ---------------------------------------------------------------- link layer

    private bool Process(byte[] data, LinkType link)
    {
        switch (link)
        {
            case LinkType.Ethernet:
            {
                if (data.Length < 14) return false;
                MapMac(data, 0);
                MapMac(data, 6);
                var offset = 14;
                var type = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(12));
                while ((type == 0x8100 || type == 0x88A8) && data.Length >= offset + 4)
                {
                    type = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 2));
                    offset += 4;
                }

                Network(data, offset, type);
                return true;
            }
            case LinkType.Raw:
            case LinkType.Ipv4:
            case LinkType.Ipv6:
                if (data.Length < 1) return false;
                Network(data, 0, (data[0] >> 4) == 6 ? (ushort)0x86DD : (ushort)0x0800);
                return true;
            case LinkType.Null:
            case LinkType.Loop:
                if (data.Length < 5) return false;
                Network(data, 4, (data[4] >> 4) == 6 ? (ushort)0x86DD : (ushort)0x0800);
                return true;
            case LinkType.LinuxSll:
            {
                if (data.Length < 16) return false;
                var addressLength = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
                if (addressLength == 6) MapMac(data, 6);
                else data.AsSpan(6, 8).Clear();
                Network(data, 16, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(14)));
                return true;
            }
            default:
                return false;
        }
    }

    private void Network(byte[] data, int offset, ushort etherType)
    {
        if (offset > data.Length) return;
        switch (etherType)
        {
            case 0x0800: Ipv4(data, offset); break;
            case 0x86DD: Ipv6(data, offset); break;
            case 0x0806: Arp(data, offset); break;
            default: data.AsSpan(offset).Clear(); break; // LLDP, STP and friends carry names and addresses
        }
    }

    private void Arp(byte[] data, int o)
    {
        if (data.Length < o + 28 || data[o + 4] != 6 || data[o + 5] != 4)
        {
            if (o < data.Length) data.AsSpan(o + 8 > data.Length ? data.Length : o + 8).Clear();
            return;
        }

        MapMac(data, o + 8);
        MapIp4(data, o + 14);
        MapMac(data, o + 18);
        MapIp4(data, o + 24);
        if (data.Length > o + 28) data.AsSpan(o + 28).Clear();
    }

    // ---------------------------------------------------------------- IPv4

    private void Ipv4(byte[] data, int o)
    {
        if (data.Length < o + 20 || (data[o] >> 4) != 4) { data.AsSpan(o).Clear(); return; }
        var ihl = (data[o] & 15) * 4;
        var total = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(o + 2));
        if (ihl < 20 || total < ihl || data.Length < o + ihl) { data.AsSpan(o + 20 > data.Length ? data.Length : o + 20).Clear(); return; }

        MapIp4(data, o + 12);
        MapIp4(data, o + 16);
        if (ihl > 20) data.AsSpan(o + 20, ihl - 20).Clear(); // options may hold addresses

        var end = Math.Min(data.Length, o + total);
        var complete = o + total <= data.Length;
        if (end < data.Length) data.AsSpan(end).Clear(); // Ethernet padding
        var flags = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(o + 6));
        var fragmentOffset = flags & 0x1FFF;
        var moreFragments = (flags & 0x2000) != 0;

        var segment = data.AsSpan(o + ihl, Math.Max(0, end - (o + ihl)));
        if (fragmentOffset != 0) segment.Clear();
        else Transport(segment, data[o + 9], complete && !moreFragments, data.AsSpan(o + 12, 4), data.AsSpan(o + 16, 4), false);

        data[o + 10] = 0;
        data[o + 11] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(o + 10), Checksum(data.AsSpan(o, ihl)));
    }

    // ---------------------------------------------------------------- IPv6

    private void Ipv6(byte[] data, int o)
    {
        if (data.Length < o + 40 || (data[o] >> 4) != 6) { data.AsSpan(o).Clear(); return; }
        MapIp6(data, o + 8);
        MapIp6(data, o + 24);
        var payload = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(o + 4));
        var end = payload == 0 ? data.Length : Math.Min(data.Length, o + 40 + payload);
        var complete = payload == 0 || o + 40 + payload <= data.Length;
        if (end < data.Length) data.AsSpan(end).Clear();

        var next = data[o + 6];
        var pos = o + 40;
        var fragmented = false;
        while (next is 0 or 43 or 60 or 44 && pos + 8 <= end)
        {
            var length = next == 44 ? 8 : (data[pos + 1] + 1) * 8;
            if (pos + length > end) { data.AsSpan(pos, end - pos).Clear(); return; }
            if (next == 43) data.AsSpan(pos + 2, length - 2).Clear(); // routing headers hold addresses
            if (next == 44 && (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(pos + 2)) & 0xFFF9) != 0) fragmented = true;
            next = data[pos];
            pos += length;
        }

        var segment = data.AsSpan(pos, Math.Max(0, end - pos));
        if (fragmented) segment.Clear();
        else Transport(segment, next, complete, data.AsSpan(o + 8, 16), data.AsSpan(o + 24, 16), true);
    }

    // ---------------------------------------------------------------- transport

    private void Transport(Span<byte> seg, byte protocol, bool complete, ReadOnlySpan<byte> src, ReadOnlySpan<byte> dst, bool v6)
    {
        switch (protocol)
        {
            case 6 when seg.Length >= 20:
            {
                var header = Math.Clamp((seg[12] >> 4) * 4, 20, seg.Length);
                var dnsPort = BinaryPrimitives.ReadUInt16BigEndian(seg) == 53 || BinaryPrimitives.ReadUInt16BigEndian(seg[2..]) == 53;
                if (_options.RemovePayload || (_options.ScrubDnsNames && dnsPort)) seg[header..].Clear();
                if (complete) SetChecksum(seg, 16, src, dst, protocol, v6);
                break;
            }
            case 17 when seg.Length >= 8:
            {
                var sport = BinaryPrimitives.ReadUInt16BigEndian(seg);
                var dport = BinaryPrimitives.ReadUInt16BigEndian(seg[2..]);
                var payload = seg[8..];
                if (_options.RemovePayload) payload.Clear();
                else if (_options.ScrubDnsNames && (sport is 53 or 5353 or 5355 || dport is 53 or 5353 or 5355)) ScrubDns(payload);
                var hadChecksum = BinaryPrimitives.ReadUInt16BigEndian(seg[6..]) != 0;
                if (complete && (hadChecksum || v6)) SetChecksum(seg, 6, src, dst, protocol, v6);
                break;
            }
            case 1 when !v6 && seg.Length >= 8:
            {
                var echo = seg[0] is 0 or 8;
                if (!echo || _options.RemovePayload) seg[8..].Clear();
                if (complete) SetChecksum(seg, 2, default, default, protocol, false, pseudo: false);
                break;
            }
            case 58 when seg.Length >= 8:
            {
                var echo = seg[0] is 128 or 129;
                if (!echo || _options.RemovePayload) seg[8..].Clear(); // neighbour discovery carries addresses
                if (complete) SetChecksum(seg, 2, src, dst, protocol, true);
                break;
            }
            default:
                seg.Clear();
                break;
        }
    }

    private static void SetChecksum(Span<byte> seg, int at, ReadOnlySpan<byte> src, ReadOnlySpan<byte> dst, byte protocol, bool v6, bool pseudo = true)
    {
        seg[at] = 0;
        seg[at + 1] = 0;
        uint sum = 0;
        if (pseudo)
        {
            sum = Sum(src) + Sum(dst);
            sum += v6 ? (uint)seg.Length >> 16 : 0;
            sum += (uint)seg.Length & 0xFFFF;
            sum += protocol;
        }

        sum += Sum(seg);
        var result = Fold(sum);
        if (protocol == 17 && result == 0) result = 0xFFFF;
        BinaryPrimitives.WriteUInt16BigEndian(seg[at..], result);
    }

    private static ushort Checksum(ReadOnlySpan<byte> data) => Fold(Sum(data));

    private static uint Sum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        var i = 0;
        for (; i + 1 < data.Length; i += 2) sum += (uint)(data[i] << 8 | data[i + 1]);
        if (i < data.Length) sum += (uint)(data[i] << 8);
        return sum;
    }

    private static ushort Fold(uint sum)
    {
        while (sum >> 16 != 0) sum = (sum & 0xFFFF) + (sum >> 16);
        return (ushort)~sum;
    }

    // ---------------------------------------------------------------- DNS

    private void ScrubDns(Span<byte> m)
    {
        if (m.Length < 12) { m.Clear(); return; }
        int qd = BinaryPrimitives.ReadUInt16BigEndian(m[4..]);
        int rr = BinaryPrimitives.ReadUInt16BigEndian(m[6..]) + BinaryPrimitives.ReadUInt16BigEndian(m[8..]) + BinaryPrimitives.ReadUInt16BigEndian(m[10..]);
        var pos = 12;
        for (var i = 0; i < qd; i++)
        {
            pos = ScrubName(m, pos, m.Length);
            if (pos < 0 || pos + 4 > m.Length) { ClearFrom(m, pos); return; }
            pos += 4;
        }

        for (var i = 0; i < rr; i++)
        {
            pos = ScrubName(m, pos, m.Length);
            if (pos < 0 || pos + 10 > m.Length) { ClearFrom(m, pos); return; }
            var type = BinaryPrimitives.ReadUInt16BigEndian(m[pos..]);
            var length = BinaryPrimitives.ReadUInt16BigEndian(m[(pos + 8)..]);
            var start = pos + 10;
            if (start + length > m.Length) { ClearFrom(m, start); return; }
            var data = m.Slice(start, length);
            switch (type)
            {
                case 1 when length == 4: MapIp4(data, 0); break;
                case 28 when length == 16: MapIp6(data, 0); break;
                case 2 or 5 or 12: ScrubName(data, 0, data.Length); break;
                case 15 when length > 2: ScrubName(data, 2, data.Length); break;
                default: data.Clear(); break;
            }

            pos = start + length;
        }

        if (pos < m.Length) m[pos..].Clear();
    }

    private static void ClearFrom(Span<byte> m, int pos)
    {
        if (pos is >= 0 && pos < m.Length) m[pos..].Clear();
        else if (pos < 0) m.Clear();
    }

    /// <summary>Replaces the labels of the name at <paramref name="pos"/>; returns the position after the name or -1.</summary>
    private int ScrubName(Span<byte> m, int pos, int limit)
    {
        while (pos < limit)
        {
            var length = m[pos];
            if (length == 0) return pos + 1;
            if ((length & 0xC0) == 0xC0) return pos + 2 <= limit ? pos + 2 : -1;
            if ((length & 0xC0) != 0 || pos + 1 + length > limit) return -1;
            var label = System.Text.Encoding.ASCII.GetString(m.Slice(pos + 1, length));
            if (!KeptLabels.Contains(label))
            {
                if (!_labels.TryGetValue(label, out var pseudo)) _labels[label] = pseudo = Pseudonym(label);
                for (var i = 0; i < length; i++) m[pos + 1 + i] = (byte)pseudo[i];
            }

            pos += 1 + length;
        }

        return -1;
    }

    private string Pseudonym(string label)
    {
        // Deterministic within one run: FNV-1a over salt and label drives a small generator.
        ulong h = 14695981039346656037UL;
        foreach (var b in _salt) { h ^= b; h *= 1099511628211UL; }
        foreach (var c in label.ToLowerInvariant()) { h ^= c; h *= 1099511628211UL; }
        var chars = new char[label.Length];
        for (var i = 0; i < chars.Length; i++)
        {
            h ^= h >> 12; h ^= h << 25; h ^= h >> 27;
            chars[i] = (char)('a' + (int)((h * 2685821657736338717UL) >> 59) % 26);
        }

        return new string(chars);
    }

    // ---------------------------------------------------------------- address mapping

    private void MapMac(Span<byte> d, int at) => MapMac(d, at, 0);

    private void MapMac(byte[] d, int at) => MapMac(d.AsSpan(), at, 0);

    private void MapMac(Span<byte> d, int at, int _)
    {
        if (at + 6 > d.Length || (d[at] & 1) != 0) return; // broadcast and multicast stay readable
        var key = Convert.ToHexString(d.Slice(at, 6));
        if (!_macs.TryGetValue(key, out var mapped))
        {
            var n = ++_mac;
            _macs[key] = mapped = [0x02, 0x00, 0x00, (byte)(n >> 16), (byte)(n >> 8), (byte)n];
        }

        mapped.CopyTo(d[at..]);
    }

    private void MapIp4(byte[] d, int at) => MapIp4(d.AsSpan(), at);

    private void MapIp4(Span<byte> d, int at)
    {
        if (at + 4 > d.Length) return;
        byte a = d[at], b = d[at + 1];
        if (a == 0 || a == 127 || a >= 224) return; // unspecified, loopback, multicast, broadcast
        var key = Convert.ToHexString(d.Slice(at, 4));
        if (!_ip4.TryGetValue(key, out var mapped))
        {
            var isPrivate = a == 10 || a == 172 && b is >= 16 and <= 31 || a == 192 && b == 168 || a == 169 && b == 254;
            var n = isPrivate ? ++_private4 : ++_public4;
            mapped = [isPrivate ? (byte)10 : (byte)11, (byte)(n >> 16), (byte)(n >> 8), (byte)n];
            _ip4[key] = mapped;
        }

        mapped.CopyTo(d[at..]);
    }

    private void MapIp6(byte[] d, int at) => MapIp6(d.AsSpan(), at);

    private void MapIp6(Span<byte> d, int at)
    {
        if (at + 16 > d.Length) return;
        var s = d.Slice(at, 16);
        if (s[0] == 0xFF || s.IndexOfAnyExcept((byte)0) < 0 || (s[..15].IndexOfAnyExcept((byte)0) < 0 && s[15] == 1)) return;
        var key = Convert.ToHexString(s);
        if (!_ip6.TryGetValue(key, out var mapped))
        {
            var linkLocal = s[0] == 0xFE && (s[1] & 0xC0) == 0x80;
            var isPrivate = (s[0] & 0xFE) == 0xFC;
            var n = linkLocal ? ++_linkLocal6 : isPrivate ? ++_private6 : ++_public6;
            mapped = new byte[16];
            if (linkLocal) { mapped[0] = 0xFE; mapped[1] = 0x80; }
            else if (isPrivate) { mapped[0] = 0xFD; }
            else { mapped[0] = 0x20; mapped[1] = 0x01; mapped[2] = 0x0D; mapped[3] = 0xB8; mapped[4] = 0x01; }
            mapped[12] = (byte)(n >> 24); mapped[13] = (byte)(n >> 16); mapped[14] = (byte)(n >> 8); mapped[15] = (byte)n;
            _ip6[key] = mapped;
        }

        mapped.CopyTo(d[at..]);
    }

    /// <summary>Anonymises a whole set of packets in order.</summary>
    public static (IReadOnlyList<ExportItem> Items, AnonymizeReport Report, IReadOnlyList<(string Kind, string From, string To)> Examples) Run(IEnumerable<RawPacket> packets, AnonymizeOptions options)
    {
        var anonymizer = new PacketAnonymizer(options);
        var items = new List<ExportItem>();
        foreach (var p in packets)
        {
            var result = anonymizer.Apply(p);
            if (result is not null) items.Add(new ExportItem(result));
        }

        return (items, anonymizer.Report, anonymizer.Examples());
    }
}
