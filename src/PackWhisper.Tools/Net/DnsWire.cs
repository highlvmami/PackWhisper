using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace PackWhisper.Tools.Net;

public sealed record DnsRecord(string Name, string Type, int Ttl, string Data);
public sealed record DnsMessage(int Id, bool Response, bool Truncated, int Rcode, IReadOnlyList<DnsRecord> Answers, IReadOnlyList<DnsRecord> Authority, IReadOnlyList<DnsRecord> Additional);

/// <summary>Minimal DNS wire format for the step-by-step resolver (J3). Own code so the Tools project stays independent of the dissectors.</summary>
public static class DnsWire
{
    public static readonly IReadOnlyDictionary<string, int> Types = new Dictionary<string, int>
    { ["A"] = 1, ["NS"] = 2, ["CNAME"] = 5, ["SOA"] = 6, ["PTR"] = 12, ["MX"] = 15, ["TXT"] = 16, ["AAAA"] = 28 };

    public static string TypeName(int t) => Types.FirstOrDefault(p => p.Value == t).Key ?? $"TYPE{t}";

    public static byte[] BuildQuery(int id, string name, string type)
    {
        if (!Types.TryGetValue(type.ToUpperInvariant(), out var t)) throw new ArgumentException("type");
        var ms = new MemoryStream();
        Span<byte> h = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(h, (ushort)id);
        BinaryPrimitives.WriteUInt16BigEndian(h[4..], 1); // QDCOUNT, RD off: iterative
        ms.Write(h);
        foreach (var label in name.TrimEnd('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var b = Encoding.ASCII.GetBytes(label);
            if (b.Length is 0 or > 63) throw new ArgumentException("label");
            ms.WriteByte((byte)b.Length);
            ms.Write(b);
        }
        ms.WriteByte(0);
        Span<byte> q = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(q, (ushort)t);
        BinaryPrimitives.WriteUInt16BigEndian(q[2..], 1);
        ms.Write(q);
        return ms.ToArray();
    }

    /// <summary>Returns null when the bytes are not a valid message.</summary>
    public static DnsMessage? Parse(byte[] d)
    {
        try
        {
            if (d.Length < 12) return null;
            var id = BinaryPrimitives.ReadUInt16BigEndian(d);
            var flags = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(2));
            int qd = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4)), an = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(6));
            int ns = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(8)), ar = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(10));
            var p = 12;
            for (var i = 0; i < qd; i++) { ReadName(d, ref p); p += 4; }
            var answers = ReadRecords(d, ref p, an);
            var auth = ReadRecords(d, ref p, ns);
            var add = ReadRecords(d, ref p, ar);
            return new DnsMessage(id, (flags & 0x8000) != 0, (flags & 0x200) != 0, flags & 0xf, answers, auth, add);
        }
        catch (Exception) { return null; }
    }

    private static List<DnsRecord> ReadRecords(byte[] d, ref int p, int n)
    {
        var list = new List<DnsRecord>();
        for (var i = 0; i < n; i++)
        {
            var name = ReadName(d, ref p);
            var type = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p));
            var ttl = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p + 4));
            int len = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 8));
            p += 10;
            if (p + len > d.Length) throw new InvalidDataException();
            list.Add(new DnsRecord(name, TypeName(type), ttl, ReadData(d, type, p, len)));
            p += len;
        }
        return list;
    }

    private static string ReadData(byte[] d, int type, int p, int len)
    {
        switch (type)
        {
            case 1 when len == 4: return new IPAddress(d.AsSpan(p, 4)).ToString();
            case 28 when len == 16: return new IPAddress(d.AsSpan(p, 16)).ToString();
            case 2 or 5 or 12: { var q = p; return ReadName(d, ref q); }
            case 15: { var q = p + 2; return $"{BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p))} {ReadName(d, ref q)}"; }
            case 6: { var q = p; var m = ReadName(d, ref q); var r = ReadName(d, ref q); return $"{m} {r} {BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(q))}"; }
            case 16:
            {
                var sb = new StringBuilder();
                for (var q = p; q < p + len;) { int l = d[q++]; sb.Append(Encoding.UTF8.GetString(d, q, Math.Min(l, p + len - q))); q += l; }
                return sb.ToString();
            }
            default: return $"({len} bytes)";
        }
    }

    public static string ReadName(byte[] d, ref int p)
    {
        var sb = new StringBuilder();
        var pos = p;
        var jumped = false;
        for (var hops = 0; hops < 64; hops++)
        {
            int l = d[pos];
            if (l == 0) { pos++; if (!jumped) p = pos; return sb.Length == 0 ? "." : sb.ToString().TrimEnd('.'); }
            if ((l & 0xc0) == 0xc0)
            {
                var target = ((l & 0x3f) << 8) | d[pos + 1];
                if (!jumped) p = pos + 2;
                jumped = true;
                pos = target;
                continue;
            }
            sb.Append(Encoding.ASCII.GetString(d, pos + 1, l)).Append('.');
            pos += 1 + l;
        }
        throw new InvalidDataException("name loop");
    }
}
