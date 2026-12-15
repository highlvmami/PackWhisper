using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// HTTP/2 without TLS (h2c, and gRPC on plain ports): frames are read from the connection preface or when the segment holds whole
/// frames. Header blocks are decoded as far as HPACK allows without the Huffman table; values that use Huffman coding show as hidden.
/// Inside TLS the frames are encrypted and cannot be seen.
/// </summary>
public sealed class Http2Dissector : IProtocolDissector
{
    private static readonly string[] FrameTypes = ["DATA", "HEADERS", "PRIORITY", "RST_STREAM", "SETTINGS", "PUSH_PROMISE", "PING", "GOAWAY", "WINDOW_UPDATE", "CONTINUATION"];
    private static readonly byte[] Preface = "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.ToArray();

    private static readonly string[] StaticTable =
    [
        "", ":authority", ":method GET", ":method POST", ":path /", ":path /index.html", ":scheme http", ":scheme https",
        ":status 200", ":status 204", ":status 206", ":status 304", ":status 400", ":status 404", ":status 500", "accept-charset",
        "accept-encoding gzip, deflate", "accept-language", "accept-ranges", "accept", "access-control-allow-origin", "age", "allow",
        "authorization", "cache-control", "content-disposition", "content-encoding", "content-language", "content-length", "content-location",
        "content-range", "content-type", "cookie", "date", "etag", "expect", "expires", "from", "host", "if-match", "if-modified-since",
        "if-none-match", "if-range", "if-unmodified-since", "last-modified", "link", "location", "max-forwards", "proxy-authenticate",
        "proxy-authorization", "range", "referer", "refresh", "retry-after", "server", "set-cookie", "strict-transport-security",
        "transfer-encoding", "user-agent", "vary", "via", "www-authenticate",
    ];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.http2", "HTTP/2", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 7);

    private static int FrameStart(ReadOnlySpan<byte> d) => d.Length >= Preface.Length && d[..Preface.Length].SequenceEqual(Preface) ? Preface.Length : 0;

    /// <summary>True when the bytes from <paramref name="start"/> on are whole, plausible frames.</summary>
    private static bool Tiles(ReadOnlySpan<byte> d, int start)
    {
        var pos = start;
        var count = 0;
        while (pos + 9 <= d.Length)
        {
            var len = (d[pos] << 16) | (d[pos + 1] << 8) | d[pos + 2];
            var type = d[pos + 3];
            if (type > 9 || len > 1 << 20 || (d[pos + 5] & 0x80) != 0) return false;
            if (pos + 9 + len > d.Length) return false;
            if (type == 4 && len % 6 != 0) return false;
            if (type == 8 && len != 4) return false;
            if (type == 6 && len != 8) return false;
            pos += 9 + len;
            count++;
        }

        return count > 0 && pos == d.Length;
    }

    public bool CanDissect(DissectionContext c)
    {
        if (!Dx.Tcp(c) || c.Length < 9) return false;
        var start = FrameStart(c.Data);
        return start > 0 || Tiles(c.Data, 0);
    }

    private static int Integer(ReadOnlySpan<byte> d, ref int pos, int prefixBits)
    {
        var max = (1 << prefixBits) - 1;
        var v = d[pos++] & max;
        if (v < max) return v;
        var shift = 0;
        while (pos < d.Length)
        {
            var b = d[pos++];
            v += (b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
            if (shift > 21) break;
        }

        return v;
    }

    private static string Literal(ReadOnlySpan<byte> d, ref int pos)
    {
        if (pos >= d.Length) return "";
        var huffman = (d[pos] & 0x80) != 0;
        var len = Integer(d, ref pos, 7);
        if (len < 0 || pos + len > d.Length) { pos = d.Length; return ""; }
        var text = huffman ? $"<{len} bytes, Huffman coded>" : Encoding.ASCII.GetString(d.Slice(pos, len));
        pos += len;
        return text;
    }

    internal static List<string> DecodeHeaders(ReadOnlySpan<byte> block)
    {
        var result = new List<string>();
        var pos = 0;
        while (pos < block.Length && result.Count < 30)
        {
            var b = block[pos];
            if ((b & 0x80) != 0)
            {
                var index = Integer(block, ref pos, 7);
                result.Add(index is > 0 and < 62 ? StaticTable[index].Replace(' ', '=') : $"indexed header {index} (dynamic table)");
            }
            else if ((b & 0xE0) == 0x20) Integer(block, ref pos, 5); // table size update
            else
            {
                var prefix = (b & 0x40) != 0 ? 6 : 4;
                var index = Integer(block, ref pos, prefix);
                var name = index is > 0 and < 62 ? StaticTable[index].Split(' ')[0] : index == 0 ? Literal(block, ref pos) : $"header {index}";
                var value = Literal(block, ref pos);
                result.Add($"{name}={value}");
            }
        }

        return result;
    }

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var pos = FrameStart(d);
        var fields = new List<ProtocolField>();
        var types = new List<string>();
        var grpc = false;
        if (pos > 0) fields.Add(new("http2.preface", "connection preface (client starts HTTP/2)", c.Offset, pos));
        while (pos + 9 <= d.Length)
        {
            var len = (d[pos] << 16) | (d[pos + 1] << 8) | d[pos + 2];
            int type = d[pos + 3];
            var flags = d[pos + 4];
            var stream = Dx.U32(d, pos + 5) & 0x7FFFFFFF;
            var name = type < FrameTypes.Length ? FrameTypes[type] : $"type {type}";
            var available = Math.Min(len, d.Length - pos - 9);
            fields.Add(new("http2.frame", $"{name}, stream {stream}, {len} bytes, flags 0x{flags:x2}", c.Offset + pos, 9 + available));
            types.Add(name);
            var body = d.Slice(pos + 9, available);
            if (type == 1 && available > 0)
            {
                var skip = 0;
                var end = body.Length;
                if ((flags & 0x08) != 0 && body.Length > 0) { skip = 1; end -= body[0]; }
                if ((flags & 0x20) != 0) skip += 5;
                if (skip < end && end <= body.Length)
                    foreach (var h in DecodeHeaders(body[skip..end]))
                    {
                        fields.Add(new("http2.header", h, c.Offset + pos + 9, available));
                        if (h.StartsWith("content-type=application/grpc", StringComparison.Ordinal)) grpc = true;
                    }
            }
            else if (type == 0 && available >= 5 && body[0] <= 1 && Dx.U32(body, 1) == body.Length - 5)
            {
                grpc = true;
                fields.Add(new("grpc.message", $"{body.Length - 5} bytes{(body[0] == 1 ? ", compressed" : "")}", c.Offset + pos + 9, available));
            }

            pos += 9 + len;
        }

        var summary = (grpc ? "gRPC / HTTP2 " : "HTTP/2 ") + string.Join(", ", types.Distinct().Take(4));
        return Dx.Done(c, grpc ? ProtocolIds.Grpc : ProtocolIds.Http2, grpc ? "gRPC" : "HTTP/2", summary.Trim(), fields);
    }
}

/// <summary>
/// WebSocket frames on plain HTTP ports after the upgrade. A segment is taken as a frame only when the length in the frame header
/// matches the segment exactly. Encrypted (wss) connections cannot be read.
/// </summary>
public sealed class WebSocketDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Opcodes = new()
    {
        [0] = "Continuation", [1] = "Text", [2] = "Binary", [8] = "Close", [9] = "Ping", [10] = "Pong",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.websocket", "WebSocket", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 8);

    private static bool Parse(ReadOnlySpan<byte> d, out int opcode, out bool masked, out long length, out int header)
    {
        opcode = 0;
        masked = false;
        length = 0;
        header = 2;
        if (d.Length < 2 || (d[0] & 0x70) != 0) return false;
        opcode = d[0] & 0xF;
        if (!Opcodes.ContainsKey(opcode)) return false;
        masked = (d[1] & 0x80) != 0;
        length = d[1] & 0x7F;
        if (length == 126 && d.Length >= 4) { length = Dx.U16(d, 2); header = 4; }
        else if (length == 127 && d.Length >= 10) { length = (long)Dx.U32(d, 6); header = 10; }
        else if (length >= 126) return false;
        if (masked) header += 4;
        return header + length == d.Length;
    }

    public bool CanDissect(DissectionContext c) =>
        Dx.Tcp(c) && c.Length >= 2 && Dx.Port(c, 80, 8080, 8000, 3000, 8888, 9000) && Parse(c.Data, out _, out _, out _, out _);

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        Parse(d, out var op, out var masked, out var length, out var header);
        var name = Opcodes[op];
        var fields = new List<ProtocolField>
        {
            new("websocket.opcode", name, c.Offset, 1),
            new("websocket.final", (d[0] & 0x80) != 0 ? "last fragment" : "more fragments follow", c.Offset, 1),
            new("websocket.masked", masked ? "yes (client to server)" : "no", c.Offset + 1, 1),
            new("websocket.length", $"{length} bytes", c.Offset + 1, 1),
        };
        if (op == 1 && length > 0)
        {
            var text = new byte[Math.Min(length, 100)];
            for (var i = 0; i < text.Length; i++) text[i] = masked ? (byte)(d[header + i] ^ d[header - 4 + i % 4]) : d[header + i];
            fields.Add(new("websocket.text", Dx.Ascii(text, 100), c.Offset + header, text.Length));
        }

        return Dx.Done(c, ProtocolIds.WebSocket, "WebSocket", $"WebSocket {name}, {length} bytes", fields);
    }
}
