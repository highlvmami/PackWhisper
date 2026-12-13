using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace PackWhisper.Insights.Analysis;

/// <summary>One file found in an HTTP response. <see cref="Data"/> is only filled when the file itself is requested.</summary>
public sealed record ExtractedFile(
    string Connection, int Index, string Name, string ContentType, int Status, long Size, string Sha256, bool Complete, string Host, string Path, byte[]? Data = null);

/// <summary>
/// Finds files in the HTTP responses of a capture (plain HTTP only; TLS content is encrypted). The server's bytes of a
/// connection are cut into responses by Content-Length or chunked encoding, gzip is undone with a size limit, and the
/// request that came first gives the name. Nothing is written anywhere: the user saves a file with an explicit click.
/// </summary>
public static class FileExtractor
{
    public const int MaxStreamBytes = 64 * 1024 * 1024;
    public const int MaxFileBytes = 64 * 1024 * 1024;

    public static IReadOnlyList<ExtractedFile> Find(AnalysisInput input, bool includeData = false, string? onlyConnection = null, TlsKeyLog? keys = null)
    {
        var result = new List<ExtractedFile>();
        foreach (var connection in input.Connections.Where(c => c.Transport == "tcp" && (onlyConnection is null || c.Key == onlyConnection)))
        {
            var stream = keys is not null ? TlsDecryptor.Decrypt(input, connection.Key, keys) : null;
            if (stream is null && FollowStream.Build(input, connection.Key, MaxStreamBytes) is { } plainStream) stream = plainStream;
            if (stream is null) continue;
            var client = Concat(stream.Chunks.Where(c => c.FromClient));
            var server = Concat(stream.Chunks.Where(c => !c.FromClient));
            if (server.Length < 12 || !StartsWithHttp(server)) continue;
            var requests = ParseRequests(client);
            var index = 0;
            foreach (var response in ParseResponses(server))
            {
                var request = index < requests.Count ? requests[index] : null;
                var name = NameFor(response, request);
                var data = response.Body;
                if (response.Headers.TryGetValue("content-encoding", out var enc) && enc.Contains("gzip", StringComparison.OrdinalIgnoreCase))
                    data = Gunzip(data) ?? data;
                if (data.Length == 0) { index++; continue; }
                result.Add(new ExtractedFile(
                    connection.Key, index, name,
                    response.Headers.GetValueOrDefault("content-type")?.Split(';')[0].Trim() ?? "",
                    response.Status, data.Length, Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), response.Complete,
                    request?.Host ?? input.Host(connection), request?.Path ?? "", includeData ? data : null));
                index++;
            }
        }
        return result;
    }

    public static ExtractedFile? Get(AnalysisInput input, string connection, int index, TlsKeyLog? keys = null) =>
        Find(input, includeData: true, onlyConnection: connection, keys: keys).FirstOrDefault(f => f.Index == index);

    /// <summary>A name that is safe to use as a file name: no folders, no control characters, no reserved device names.</summary>
    public static string SafeName(string name, string fallback)
    {
        var last = name.Replace('\\', '/').Split('/').LastOrDefault() ?? "";
        var clean = new string(last.Where(c => !char.IsControl(c) && "<>:\"|?*".IndexOf(c) < 0).ToArray()).Trim(' ', '.');
        if (clean.Length > 120) clean = clean[..120];
        var stem = clean.Split('.')[0].ToUpperInvariant();
        if (clean.Length == 0 || stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
            return fallback;
        return clean;
    }

    // ---------- HTTP parsing ----------

    private sealed record Request(string Method, string Path, string Host);

    private sealed record Response(int Status, Dictionary<string, string> Headers, byte[] Body, bool Complete);

    private static byte[] Concat(IEnumerable<StreamChunk> chunks) => chunks.SelectMany(c => c.Data).ToArray();

    private static bool StartsWithHttp(byte[] data, int at = 0) =>
        data.Length >= at + 5 && data[at] == 'H' && data[at + 1] == 'T' && data[at + 2] == 'T' && data[at + 3] == 'P' && data[at + 4] == '/';

    private static int IndexOfHeaderEnd(byte[] data, int from)
    {
        for (var i = from; i + 3 < data.Length; i++)
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n') return i;
        return -1;
    }

    private static Dictionary<string, string> ParseHeaders(string text)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split("\r\n").Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    private static List<Request> ParseRequests(byte[] data)
    {
        var list = new List<Request>();
        var pos = 0;
        string[] methods = ["GET ", "POST ", "PUT ", "HEAD ", "DELETE ", "OPTIONS ", "PATCH "];
        while (pos < data.Length)
        {
            var end = IndexOfHeaderEnd(data, pos);
            if (end < 0) break;
            var head = Encoding.Latin1.GetString(data, pos, end - pos);
            if (!methods.Any(m => head.StartsWith(m, StringComparison.Ordinal))) break;
            var parts = head.Split("\r\n")[0].Split(' ');
            var headers = ParseHeaders(head);
            list.Add(new Request(parts[0], parts.Length > 1 ? parts[1] : "", headers.GetValueOrDefault("host") ?? ""));
            pos = end + 4;
            if (headers.TryGetValue("content-length", out var cl) && int.TryParse(cl, out var n) && n > 0) pos += Math.Min(n, data.Length - pos);
        }
        return list;
    }

    private static IEnumerable<Response> ParseResponses(byte[] data)
    {
        var pos = 0;
        while (pos < data.Length)
        {
            if (!StartsWithHttp(data, pos)) yield break;
            var end = IndexOfHeaderEnd(data, pos);
            if (end < 0) yield break;
            var head = Encoding.Latin1.GetString(data, pos, end - pos);
            var first = head.Split("\r\n")[0].Split(' ');
            var status = first.Length > 1 && int.TryParse(first[1], out var st) ? st : 0;
            var headers = ParseHeaders(head);
            var bodyStart = end + 4;
            byte[] body;
            var complete = true;
            var bodyless = status is 204 or 304 || status / 100 == 1;
            if (bodyless) { body = []; pos = bodyStart; }
            else if (headers.TryGetValue("transfer-encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                body = DecodeChunked(data, bodyStart, out var next, out complete);
                pos = next;
            }
            else if (headers.TryGetValue("content-length", out var cl) && long.TryParse(cl, out var n) && n >= 0)
            {
                var available = Math.Min(n, data.Length - bodyStart);
                complete = available == n;
                body = data[bodyStart..(bodyStart + (int)available)];
                pos = bodyStart + (int)available;
            }
            else
            {
                // No length: the body runs until the connection closes.
                body = data[bodyStart..];
                pos = data.Length;
            }

            if (body.Length > MaxFileBytes) { body = body[..MaxFileBytes]; complete = false; }
            yield return new Response(status, headers, body, complete);
        }
    }

    private static byte[] DecodeChunked(byte[] data, int start, out int next, out bool complete)
    {
        var body = new List<byte>();
        var pos = start;
        complete = false;
        while (pos < data.Length)
        {
            var lineEnd = Array.IndexOf(data, (byte)'\n', pos);
            if (lineEnd < 0) break;
            var sizeText = Encoding.ASCII.GetString(data, pos, lineEnd - pos).Trim().Split(';')[0];
            if (!int.TryParse(sizeText, System.Globalization.NumberStyles.HexNumber, null, out var size) || size < 0) break;
            pos = lineEnd + 1;
            if (size == 0) { complete = true; pos = Math.Min(data.Length, pos + 2); break; }
            var take = Math.Min(size, data.Length - pos);
            body.AddRange(data.AsSpan(pos, take).ToArray());
            pos += take + 2;
            if (take < size || body.Count > MaxFileBytes) break;
        }
        next = Math.Min(pos, data.Length);
        return body.ToArray();
    }

    private static byte[]? Gunzip(byte[] data)
    {
        try
        {
            using var input = new MemoryStream(data);
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = gz.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
                if (output.Length > MaxFileBytes) return null; // refuse to inflate a zip bomb
            }
            return output.ToArray();
        }
        catch (InvalidDataException) { return null; }
    }

    private static string NameFor(Response response, Request? request)
    {
        if (response.Headers.TryGetValue("content-disposition", out var cd))
        {
            var m = System.Text.RegularExpressions.Regex.Match(cd, "filename\\*?=(?:UTF-8'')?\"?([^\";]+)\"?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) return SafeName(Uri.UnescapeDataString(m.Groups[1].Value), "download");
        }
        var path = request?.Path.Split('?')[0].TrimEnd('/') ?? "";
        var fromPath = SafeName(Uri.UnescapeDataString(path), "");
        if (fromPath.Length > 0) return fromPath;
        var ext = (response.Headers.GetValueOrDefault("content-type") ?? "") switch
        {
            var t when t.StartsWith("text/html") => ".html",
            var t when t.StartsWith("image/png") => ".png",
            var t when t.StartsWith("image/jpeg") => ".jpg",
            var t when t.StartsWith("application/json") => ".json",
            var t when t.StartsWith("text/plain") => ".txt",
            _ => ".bin",
        };
        return "file" + ext;
    }
}
