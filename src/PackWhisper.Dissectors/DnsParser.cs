using System.Net;
using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// DNS message format (RFC 1035 section 4, Kurose &amp; Ross 2.4.3): a 12-byte header,
/// then questions and resource records. Names use "compression": a two-byte pointer
/// (top bits 11) can refer back to a name earlier in the message to save space.
/// Also used by the step-by-step resolver tool (J3).
/// </summary>
public static class DnsParser
{
    public sealed class DnsFormatException(string message) : Exception(message);

    /// <summary>Parses a DNS message. <paramref name="fields"/> collects header/record fields at <paramref name="baseOffset"/>.</summary>
    public static DnsMessage Parse(ReadOnlySpan<byte> m, int baseOffset = 0, List<ProtocolField>? fields = null)
    {
        if (m.Length < 12) throw new DnsFormatException("DNS header truncated");
        var id = Formatting.U16(m, 0);
        var flags = Formatting.U16(m, 2);
        int qd = Formatting.U16(m, 4), an = Formatting.U16(m, 6), ns = Formatting.U16(m, 8), ar = Formatting.U16(m, 10);
        var isResponse = (flags & 0x8000) != 0;
        var opcode = (flags >> 11) & 0xF;
        var rcode = flags & 0xF;
        fields?.AddRange(
        [
            new("dns.id", Formatting.Hex(id, 4), baseOffset, 2),
            new("dns.flags", Formatting.Hex(flags, 4) + (isResponse ? $" (response, {DnsTypes.ResponseCodeName(rcode)})" : " (query)"), baseOffset + 2, 2,
                Children:
                [
                    new("dns.flags.response", isResponse ? "1 (response)" : "0 (query)", baseOffset + 2, 2, 0x8000),
                    new("dns.flags.opcode", opcode == 0 ? "0 (standard query)" : opcode.ToString(), baseOffset + 2, 2, 0x7800),
                    new("dns.flags.authoritative", (flags & 0x0400) != 0 ? "1" : "0", baseOffset + 2, 2, 0x0400),
                    new("dns.flags.truncated", (flags & 0x0200) != 0 ? "1" : "0", baseOffset + 2, 2, 0x0200),
                    new("dns.flags.recdesired", (flags & 0x0100) != 0 ? "1" : "0", baseOffset + 2, 2, 0x0100),
                    new("dns.flags.recavail", (flags & 0x0080) != 0 ? "1" : "0", baseOffset + 2, 2, 0x0080),
                    new("dns.flags.rcode", $"{rcode} ({DnsTypes.ResponseCodeName(rcode)})", baseOffset + 2, 2, 0x000F),
                ]),
            new("dns.count.queries", qd.ToString(), baseOffset + 4, 2),
            new("dns.count.answers", an.ToString(), baseOffset + 6, 2),
            new("dns.count.auth_rr", ns.ToString(), baseOffset + 8, 2),
            new("dns.count.add_rr", ar.ToString(), baseOffset + 10, 2),
        ]);

        var pos = 12;
        var questions = new List<DnsQuestion>();
        for (var i = 0; i < qd; i++)
        {
            var start = pos;
            var name = ReadName(m, ref pos);
            Need(m, pos, 4);
            var q = new DnsQuestion(name, Formatting.U16(m, pos), Formatting.U16(m, pos + 2));
            pos += 4;
            questions.Add(q);
            fields?.Add(new("dns.qry", $"{Display(q.Name)}: type {q.TypeName}, class {ClassName(q.Class)}", baseOffset + start, pos - start));
        }

        var answers = ReadRecords(m, ref pos, an, "dns.answer", baseOffset, fields);
        var authorities = ReadRecords(m, ref pos, ns, "dns.authority", baseOffset, fields);
        var additionals = ReadRecords(m, ref pos, ar, "dns.additional", baseOffset, fields);
        return new DnsMessage(id, isResponse, opcode, rcode, (flags & 0x0400) != 0, (flags & 0x0200) != 0,
            (flags & 0x0100) != 0, (flags & 0x0080) != 0, questions, answers, authorities, additionals);
    }

    private static List<DnsRecord> ReadRecords(ReadOnlySpan<byte> m, ref int pos, int count, string key, int baseOffset, List<ProtocolField>? fields)
    {
        var list = new List<DnsRecord>(count);
        for (var i = 0; i < count; i++)
        {
            var start = pos;
            var name = ReadName(m, ref pos);
            Need(m, pos, 10);
            var type = Formatting.U16(m, pos);
            var cls = Formatting.U16(m, pos + 2);
            var ttl = Formatting.U32(m, pos + 4);
            var rdLength = Formatting.U16(m, pos + 8);
            pos += 10;
            Need(m, pos, rdLength);
            var data = RecordData(m, pos, rdLength, type);
            pos += rdLength;
            var record = new DnsRecord(name, type, cls, ttl, data);
            list.Add(record);
            fields?.Add(new(key, type == DnsTypes.Opt
                ? "OPT (EDNS0)"
                : $"{Display(name)}: type {record.TypeName}, TTL {ttl}, {data}", baseOffset + start, pos - start));
        }

        return list;
    }

    private static string RecordData(ReadOnlySpan<byte> m, int pos, int length, ushort type)
    {
        var p = pos;
        switch (type)
        {
            case DnsTypes.A when length == 4:
                return new IPAddress(m.Slice(pos, 4)).ToString();
            case DnsTypes.Aaaa when length == 16:
                return new IPAddress(m.Slice(pos, 16)).ToString();
            case DnsTypes.Cname or DnsTypes.Ns or DnsTypes.Ptr:
                return ReadName(m, ref p);
            case DnsTypes.Mx when length >= 3:
            {
                var preference = Formatting.U16(m, pos);
                p += 2;
                return $"{preference} {ReadName(m, ref p)}";
            }
            case DnsTypes.Soa:
            {
                var mname = ReadName(m, ref p);
                var rname = ReadName(m, ref p);
                Need(m, p, 20);
                return $"{mname} {rname} serial={Formatting.U32(m, p)} minimum={Formatting.U32(m, p + 16)}";
            }
            case DnsTypes.Txt:
            {
                var parts = new List<string>();
                while (p < pos + length)
                {
                    int len = m[p++];
                    Need(m, p, len);
                    parts.Add(Encoding.UTF8.GetString(m.Slice(p, len)));
                    p += len;
                }

                return string.Join(" ", parts.Select(t => "\"" + t + "\""));
            }
            default:
                return length == 0 ? "" : $"{length} bytes";
        }
    }

    /// <summary>Reads a possibly compressed name. Pointer loops are stopped after 64 jumps.</summary>
    public static string ReadName(ReadOnlySpan<byte> m, ref int pos)
    {
        var labels = new List<string>();
        var p = pos;
        var jumped = false;
        for (var guard = 0; guard < 128; guard++)
        {
            Need(m, p, 1);
            int len = m[p];
            if (len == 0)
            {
                if (!jumped) pos = p + 1;
                return labels.Count == 0 ? "" : string.Join('.', labels);
            }

            if ((len & 0xC0) == 0xC0)
            {
                Need(m, p, 2);
                var target = ((len & 0x3F) << 8) | m[p + 1];
                if (!jumped) pos = p + 2;
                jumped = true;
                if (target >= m.Length) throw new DnsFormatException("bad compression pointer");
                p = target;
                continue;
            }

            if ((len & 0xC0) != 0) throw new DnsFormatException("unsupported label type");
            Need(m, p + 1, len);
            labels.Add(Encoding.ASCII.GetString(m.Slice(p + 1, len)));
            p += 1 + len;
        }

        throw new DnsFormatException("name too long or pointer loop");
    }

    private static void Need(ReadOnlySpan<byte> m, int pos, int count)
    {
        if (pos < 0 || pos + count > m.Length) throw new DnsFormatException("DNS message truncated");
    }

    public static string Display(string name) => name.Length == 0 ? "<Root>" : name;

    private static string ClassName(ushort cls) => cls switch { 1 => "IN", 3 => "CH", 255 => "ANY", _ => cls.ToString() };

    /// <summary>Wireshark-like one-liner: "Standard query response 0x1a2b A example.com A 93.184.216.34".</summary>
    public static string Summary(DnsMessage message)
    {
        var text = new StringBuilder(message.IsResponse ? "Standard query response " : "Standard query ");
        text.Append(Formatting.Hex(message.TransactionId, 4));
        if (message.IsResponse && message.ResponseCode != 0) text.Append(' ').Append(message.ResponseCodeName);
        foreach (var q in message.Questions) text.Append(' ').Append(q.TypeName).Append(' ').Append(Display(q.Name));
        foreach (var a in message.Answers.Take(4)) text.Append(' ').Append(a.TypeName).Append(' ').Append(a.Data);
        if (message.Answers.Count > 4) text.Append(" …");
        return text.ToString();
    }
}
