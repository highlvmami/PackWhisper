using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>Small helpers shared by the application-protocol dissectors.</summary>
internal static class Dx
{
    public static DissectionResult Done(DissectionContext c, string id, string name, string summary, List<ProtocolField> fields)
    {
        c.Facts.TopProtocol = id;
        return DissectionResult.Final(new ProtocolLayer(id, name, c.Offset, c.Length, c.Length, summary, fields));
    }

    public static bool Port(DissectionContext c, params int[] ports) =>
        ports.Contains(c.Facts.SourcePort ?? -1) || ports.Contains(c.Facts.DestinationPort ?? -1);

    public static bool Udp(DissectionContext c) => c.Facts.Transport == ProtocolIds.Udp;

    public static bool Tcp(DissectionContext c) => c.Facts.Transport == ProtocolIds.Tcp;

    public static string Ascii(ReadOnlySpan<byte> d, int max = 120)
    {
        var n = Math.Min(d.Length, max);
        var sb = new StringBuilder(n);
        for (var i = 0; i < n; i++) sb.Append(d[i] is >= 32 and < 127 ? (char)d[i] : '.');
        return sb.ToString();
    }

    /// <summary>First text line (up to CR LF or LF), at most <paramref name="max"/> characters.</summary>
    public static string FirstLine(ReadOnlySpan<byte> d, int max = 160)
    {
        var end = d.IndexOfAny((byte)'\r', (byte)'\n');
        if (end < 0) end = d.Length;
        return Ascii(d[..Math.Min(end, max)], max);
    }

    public static bool StartsWith(ReadOnlySpan<byte> d, string text)
    {
        if (d.Length < text.Length) return false;
        for (var i = 0; i < text.Length; i++) if (d[i] != text[i]) return false;
        return true;
    }

    public static ushort U16(ReadOnlySpan<byte> d, int o) => (ushort)((d[o] << 8) | d[o + 1]);

    public static uint U32(ReadOnlySpan<byte> d, int o) => (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);

    public static ushort U16Le(ReadOnlySpan<byte> d, int o) => (ushort)(d[o] | (d[o + 1] << 8));

    public static uint U32Le(ReadOnlySpan<byte> d, int o) => (uint)(d[o] | (d[o + 1] << 8) | (d[o + 2] << 16) | (d[o + 3] << 24));

    /// <summary>ASN.1 BER length at <paramref name="pos"/>; moves <paramref name="pos"/> past it. -1 when malformed.</summary>
    public static int BerLength(ReadOnlySpan<byte> d, ref int pos)
    {
        if (pos >= d.Length) return -1;
        int b = d[pos++];
        if (b < 0x80) return b;
        var n = b & 0x7F;
        if (n is 0 or > 3 || pos + n > d.Length) return -1;
        var len = 0;
        for (var i = 0; i < n; i++) len = (len << 8) | d[pos++];
        return len;
    }

    public static string Mac(ReadOnlySpan<byte> d, int o) => Formatting.Mac(d.Slice(o, 6));
}
