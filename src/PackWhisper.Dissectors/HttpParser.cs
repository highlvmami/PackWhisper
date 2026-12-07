using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// HTTP/1.x (RFC 9112, Kurose &amp; Ross 2.2): plain text request/status line, headers,
/// an empty line, then the body whose length comes from Content-Length or chunked
/// transfer coding. Only unencrypted HTTP can be read; HTTPS stays hidden inside TLS.
/// Bodies are kept only as a short preview in memory, for the screen (H3).
/// </summary>
public static class HttpParser
{
    public const int PreviewLimit = 4096;
    private const int HeaderLimit = 64 * 1024;

    private static readonly string[] Methods = ["GET ", "POST ", "PUT ", "DELETE ", "HEAD ", "OPTIONS ", "PATCH ", "CONNECT ", "TRACE "];

    public static bool StartsLikeRequest(ReadOnlySpan<byte> d)
    {
        foreach (var method in Methods)
        {
            if (d.Length >= method.Length && Encoding.ASCII.GetString(d[..method.Length]) == method) return true;
        }

        return false;
    }

    public static bool StartsLikeResponse(ReadOnlySpan<byte> d) => d.Length >= 7 && Encoding.ASCII.GetString(d[..7]) == "HTTP/1.";

    /// <summary>The first line, for the packet list.</summary>
    public static string FirstLine(ReadOnlySpan<byte> d)
    {
        var end = d.IndexOf((byte)'\r');
        if (end < 0) end = Math.Min(d.Length, 200);
        return Encoding.ASCII.GetString(d[..Math.Min(end, 200)]);
    }

    /// <summary>Incremental parser for one direction of a connection.</summary>
    public sealed class DirectionParser(bool requests)
    {
        private readonly List<byte> _buffer = new();
        private readonly Queue<string> _requestMethods = new();
        private HttpMessage? _pending;
        private long _bodyRemaining;
        private long _bodyLength;
        private bool _chunked;
        private long _chunkRemaining = -1;
        private readonly StringBuilder _preview = new();

        public bool Failed { get; private set; }

        /// <summary>Methods of requests seen in the other direction (a response to HEAD has no body).</summary>
        public void ExpectResponseTo(string method) => _requestMethods.Enqueue(method);

        public List<HttpMessage> Feed(ReadOnlySpan<byte> data)
        {
            var output = new List<HttpMessage>();
            if (Failed) return output;
            _buffer.AddRange(data.ToArray());
            while (!Failed)
            {
                if (_pending is null)
                {
                    if (!TryReadHeaders(out var headerEnd)) break;
                    _buffer.RemoveRange(0, headerEnd);
                }
                else if (_chunked)
                {
                    if (!ReadChunked()) break;
                }
                else
                {
                    var take = (int)Math.Min(_bodyRemaining, _buffer.Count);
                    AddPreview(take);
                    _bodyRemaining -= take;
                    _bodyLength += take;
                    _buffer.RemoveRange(0, take);
                    if (_bodyRemaining > 0) break;
                }

                if (_pending is not null && (_chunked ? _chunkRemaining == -2 : _bodyRemaining == 0))
                {
                    output.Add(Complete());
                }
            }

            return output;
        }

        private bool TryReadHeaders(out int consumed)
        {
            consumed = 0;
            var array = _buffer.ToArray();
            var end = array.AsSpan().IndexOf("\r\n\r\n"u8);
            if (end < 0)
            {
                if (_buffer.Count > HeaderLimit || (_buffer.Count >= 8 && !(StartsLikeRequest(array) || StartsLikeResponse(array)))) Failed = true;
                return false;
            }

            var lines = Encoding.ASCII.GetString(array, 0, end).Split("\r\n");
            consumed = end + 4;
            var first = lines[0].Split(' ', 3);
            var headers = new List<KeyValuePair<string, string>>();
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0) headers.Add(new(line[..colon].Trim(), line[(colon + 1)..].Trim()));
            }

            string? Header(string name) => headers.FirstOrDefault(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
            if (requests)
            {
                if (first.Length < 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
                {
                    Failed = true;
                    return false;
                }

                _pending = new HttpMessage(true, first[0], first[1], first[2], null, null, headers, 0, null);
                OnRequest?.Invoke(first[0]);
            }
            else
            {
                if (first.Length < 2 || !first[0].StartsWith("HTTP/1.", StringComparison.Ordinal) || !int.TryParse(first[1], out var status))
                {
                    Failed = true;
                    return false;
                }

                _pending = new HttpMessage(false, null, null, first[0], status, first.Length > 2 ? first[2] : "", headers, 0, null);
            }

            _chunked = Header("Transfer-Encoding")?.Contains("chunked", StringComparison.OrdinalIgnoreCase) == true;
            _chunkRemaining = -1;
            _bodyLength = 0;
            _preview.Clear();
            var method = requests ? null : (_requestMethods.Count > 0 ? _requestMethods.Dequeue() : null);
            var noBody = !requests && (method == "HEAD" || _pending.StatusCode is >= 100 and < 200 or 204 or 304);
            _bodyRemaining = noBody || _chunked ? 0 : long.TryParse(Header("Content-Length"), out var cl) && cl >= 0 ? cl : 0;
            if (noBody) _chunked = false;
            return true;
        }

        /// <summary>Chunked coding: "&lt;hex size&gt;\r\n&lt;data&gt;\r\n" … "0\r\n\r\n". Sets _chunkRemaining = -2 when done.</summary>
        private bool ReadChunked()
        {
            while (true)
            {
                if (_chunkRemaining == -1)
                {
                    var array = _buffer.ToArray();
                    var lineEnd = array.AsSpan().IndexOf("\r\n"u8);
                    if (lineEnd < 0) return false;
                    var sizeText = Encoding.ASCII.GetString(array, 0, lineEnd).Split(';')[0].Trim();
                    if (!long.TryParse(sizeText, System.Globalization.NumberStyles.HexNumber, null, out var size))
                    {
                        Failed = true;
                        return false;
                    }

                    _buffer.RemoveRange(0, lineEnd + 2);
                    if (size == 0)
                    {
                        // trailer section ends with an empty line
                        var rest = _buffer.ToArray();
                        var trailerEnd = rest.AsSpan().IndexOf("\r\n"u8);
                        if (trailerEnd < 0)
                        {
                            _chunkRemaining = -3;
                            return false;
                        }

                        _buffer.RemoveRange(0, trailerEnd + 2);
                        _chunkRemaining = -2;
                        return true;
                    }

                    _chunkRemaining = size + 2; // data + CRLF
                }
                else if (_chunkRemaining == -3)
                {
                    var rest = _buffer.ToArray();
                    var trailerEnd = rest.AsSpan().IndexOf("\r\n"u8);
                    if (trailerEnd < 0) return false;
                    _buffer.RemoveRange(0, trailerEnd + 2);
                    _chunkRemaining = -2;
                    return true;
                }

                var take = (int)Math.Min(_chunkRemaining, _buffer.Count);
                if (take == 0) return false;
                var dataBytes = (int)Math.Min(take, Math.Max(0, _chunkRemaining - 2));
                AddPreview(dataBytes);
                _bodyLength += dataBytes;
                _chunkRemaining -= take;
                _buffer.RemoveRange(0, take);
                if (_chunkRemaining > 0) return false;
                _chunkRemaining = -1;
            }
        }

        private void AddPreview(int count)
        {
            var room = PreviewLimit - _preview.Length;
            if (room <= 0 || count <= 0) return;
            _preview.Append(Encoding.UTF8.GetString(_buffer.GetRange(0, Math.Min(room, count)).ToArray()));
        }

        private HttpMessage Complete()
        {
            var message = _pending! with { BodyLength = _bodyLength, BodyPreview = _preview.Length > 0 ? _preview.ToString() : null };
            _pending = null;
            _chunked = false;
            _chunkRemaining = -1;
            _bodyRemaining = 0;
            return message;
        }

        public event Action<string>? OnRequest;
    }
}

/// <summary>Per-packet HTTP view: the request/status line, or "continuation".</summary>
public sealed class HttpDissector : IProtocolDissector
{
    private static readonly int[] HttpPorts = [80, 8080, 8000, 8008, 3128];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.http", "HTTP", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 6);

    public bool CanDissect(DissectionContext context) =>
        HttpParser.StartsLikeRequest(context.Data) || HttpParser.StartsLikeResponse(context.Data)
        || (context.Length > 0 && (HttpPorts.Contains(context.Facts.SourcePort ?? 0) || HttpPorts.Contains(context.Facts.DestinationPort ?? 0)));

    public DissectionResult Dissect(DissectionContext context)
    {
        var d = context.Data;
        var starts = HttpParser.StartsLikeRequest(d) || HttpParser.StartsLikeResponse(d);
        var summary = starts ? HttpParser.FirstLine(d) : "Continuation";
        var fields = new List<ProtocolField>();
        if (starts)
        {
            var lineEnd = d.IndexOf("\r\n"u8);
            var first = lineEnd < 0 ? d.Length : lineEnd;
            fields.Add(new("http.line", summary, context.Offset, first));
            var pos = first + 2;
            while (lineEnd >= 0 && pos < d.Length)
            {
                var next = d[pos..].IndexOf("\r\n"u8);
                if (next <= 0) break;
                fields.Add(new("http.header", System.Text.Encoding.ASCII.GetString(d.Slice(pos, Math.Min(next, 300))), context.Offset + pos, next));
                pos += next + 2;
            }
        }
        else
        {
            fields.Add(new("http.data", $"{d.Length} bytes", context.Offset, d.Length));
        }

        context.Facts.TopProtocol = ProtocolIds.Http;
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Http, "HTTP", context.Offset, context.Length, context.Length, summary, fields));
    }
}

/// <summary>Stream analyzer for HTTP/1.x (B5): rebuilds requests and responses from the TCP byte stream.</summary>
public sealed class HttpStreamAnalyzer : IStreamAnalyzer
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.http-stream", "HTTP/1.x", BuiltInDissectors.Version, [ProtocolIds.Http]);

    public bool Accepts(ReadOnlySpan<byte> clientPrefix, int serverPort) => HttpParser.StartsLikeRequest(clientPrefix);

    public IStreamParser CreateParser() => new Parser();

    private sealed class Parser : IStreamParser
    {
        private readonly HttpParser.DirectionParser _requests = new(requests: true);
        private readonly HttpParser.DirectionParser _responses = new(requests: false);

        public Parser() => _requests.OnRequest += _responses.ExpectResponseTo;

        public bool Done => _requests.Failed && _responses.Failed;

        public IReadOnlyList<IProtocolMessage> Feed(bool fromClient, ReadOnlySpan<byte> data) =>
            (fromClient ? _requests : _responses).Feed(data);
    }
}
