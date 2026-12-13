using System.Security.Cryptography;
using System.Text;

namespace PackWhisper.Insights.Analysis;

/// <summary>
/// Secrets from an SSLKEYLOGFILE (the NSS key log format that browsers write when the user sets SSLKEYLOGFILE).
/// Kept in memory only and never written anywhere by PackWhisper.
/// </summary>
public sealed class TlsKeyLog
{
    private readonly Dictionary<string, Dictionary<string, byte[]>> _byRandom = new(StringComparer.Ordinal);

    public int Count { get; private set; }

    public void Add(string text)
    {
        lock (_byRandom) AddLocked(text);
    }

    private void AddLocked(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3 || parts[1].Length != 64) continue;
            byte[] secret;
            try { secret = Convert.FromHexString(parts[2]); } catch (FormatException) { continue; }
            if (secret.Length is not (32 or 48 or 64)) continue;
            if (!_byRandom.TryGetValue(parts[1].ToLowerInvariant(), out var labels)) _byRandom[parts[1].ToLowerInvariant()] = labels = new(StringComparer.Ordinal);
            if (labels.TryAdd(parts[0].ToUpperInvariant(), secret)) Count++;
        }
    }

    public void Clear() { lock (_byRandom) { _byRandom.Clear(); Count = 0; } }

    public byte[]? Find(byte[] clientRandom, string label)
    {
        lock (_byRandom)
            return _byRandom.TryGetValue(Convert.ToHexString(clientRandom).ToLowerInvariant(), out var labels) && labels.TryGetValue(label, out var s) ? s : null;
    }
}

/// <summary>
/// Decrypts the application data of a TLS connection with secrets from a key log: TLS 1.3 (AES-GCM and ChaCha20-Poly1305)
/// and TLS 1.2 with AES-GCM. The result only goes to the screen or to a file the user saves (H3); nothing is stored.
/// </summary>
public static class TlsDecryptor
{
    private sealed record Record(int Type, int Version, byte[] Fragment, int StartOffset);

    private sealed record Suite(bool IsTls13, int KeyBytes, HashAlgorithmName Hash, bool ChaCha);

    /// <summary>Decrypted application data of one connection, or null when there are no secrets for it.</summary>
    public static FollowedStream? Decrypt(AnalysisInput input, string connectionKey, TlsKeyLog keys)
    {
        if (keys.Count == 0) return null;
        if (FollowStream.Build(input, connectionKey, FileExtractor.MaxStreamBytes) is not { } stream) return null;
        var clientStream = Concat(stream.Chunks, fromClient: true, out var clientMap);
        var serverStream = Concat(stream.Chunks, fromClient: false, out var serverMap);
        var clientRecords = Records(clientStream);
        var serverRecords = Records(serverStream);

        var hello = clientRecords.FirstOrDefault(r => r.Type == 22 && r.Fragment.Length >= 38 && r.Fragment[0] == 1);
        var serverHello = serverRecords.FirstOrDefault(r => r.Type == 22 && r.Fragment.Length >= 38 && r.Fragment[0] == 2);
        if (hello is null || serverHello is null) return null;
        var clientRandom = hello.Fragment[6..38];
        var serverRandom = serverHello.Fragment[6..38];
        var sessionIdLength = serverHello.Fragment[38];
        if (serverHello.Fragment.Length < 39 + sessionIdLength + 2) return null;
        var cipher = (serverHello.Fragment[39 + sessionIdLength] << 8) | serverHello.Fragment[40 + sessionIdLength];
        if (SuiteOf(cipher) is not { } suite) return null;

        Func<Record, int, byte[]?> clientOpen, serverOpen;
        if (suite.IsTls13)
        {
            var c = keys.Find(clientRandom, "CLIENT_TRAFFIC_SECRET_0");
            var s = keys.Find(clientRandom, "SERVER_TRAFFIC_SECRET_0");
            if (c is null && s is null) return null;
            clientOpen = Tls13Opener(c, suite);
            serverOpen = Tls13Opener(s, suite);
        }
        else
        {
            var master = keys.Find(clientRandom, "CLIENT_RANDOM");
            if (master is null) return null;
            var block = Tls12KeyBlock(master, clientRandom, serverRandom, suite);
            clientOpen = Tls12Opener(block.ClientKey, block.ClientIv);
            serverOpen = Tls12Opener(block.ServerKey, block.ServerIv);
        }

        var parts = new List<(int Order, int Offset, StreamChunk Chunk)>();
        Collect(clientRecords, clientOpen, true, suite.IsTls13, clientMap, parts);
        Collect(serverRecords, serverOpen, false, suite.IsTls13, serverMap, parts);
        if (parts.Count == 0) return null;

        var chunks = new List<StreamChunk>();
        long clientBytes = 0, serverBytes = 0;
        foreach (var (_, _, chunk) in parts.OrderBy(p => p.Order).ThenBy(p => p.Offset))
        {
            if (chunk.FromClient) clientBytes += chunk.Data.Length; else serverBytes += chunk.Data.Length;
            if (chunks.Count > 0 && chunks[^1].FromClient == chunk.FromClient) chunks[^1] = chunks[^1] with { Data = [.. chunks[^1].Data, .. chunk.Data] };
            else chunks.Add(chunk);
        }
        return new FollowedStream(connectionKey, chunks, clientBytes, serverBytes, stream.Truncated, stream.Retransmitted, Decrypted: true);
    }

    // ---------- records ----------

    private static byte[] Concat(IReadOnlyList<StreamChunk> chunks, bool fromClient, out List<(int Start, int Index, StreamChunk Chunk)> map)
    {
        map = [];
        var all = new List<byte>();
        for (var i = 0; i < chunks.Count; i++)
        {
            if (chunks[i].FromClient != fromClient) continue;
            map.Add((all.Count, i, chunks[i]));
            all.AddRange(chunks[i].Data);
        }
        return all.ToArray();
    }

    private static List<Record> Records(byte[] data)
    {
        var list = new List<Record>();
        var pos = 0;
        while (pos + 5 <= data.Length)
        {
            var type = data[pos];
            var length = (data[pos + 3] << 8) | data[pos + 4];
            if (type is < 20 or > 24 || data[pos + 1] != 3 || length > 18432 + 256) break; // not TLS (any more)
            if (pos + 5 + length > data.Length) break;
            list.Add(new Record(type, (data[pos + 1] << 8) | data[pos + 2], data[(pos + 5)..(pos + 5 + length)], pos));
            pos += 5 + length;
        }
        return list;
    }

    private static void Collect(List<Record> records, Func<Record, int, byte[]?> open, bool fromClient, bool tls13,
        List<(int Start, int Index, StreamChunk Chunk)> map, List<(int, int, StreamChunk)> output)
    {
        var seq = 0;
        var encrypted = tls13; // TLS 1.2 records are plain until ChangeCipherSpec
        foreach (var r in records)
        {
            if (!tls13 && r.Type == 20) { encrypted = true; seq = 0; continue; }
            if (!encrypted) continue;
            // TLS 1.3: only type 23 holds data (everything is wrapped); TLS 1.2: alerts and the Finished message count towards the sequence.
            if (!(r.Type == 23 || (!tls13 && r.Type is 21 or 22))) continue;
            var plain = open(r, seq);
            if (plain is null)
            {
                // TLS 1.3 handshake records use other keys and do not count; in TLS 1.2 a failure means a wrong key, stop counting.
                if (tls13) continue;
                seq++;
                continue;
            }
            seq++;
            byte[] content = plain;
            var type = r.Type;
            if (tls13)
            {
                var end = plain.Length;
                while (end > 0 && plain[end - 1] == 0) end--;
                if (end == 0) continue;
                type = plain[end - 1];
                content = plain[..(end - 1)];
            }
            if (type != 23 || content.Length == 0) continue;
            var m = map.LastOrDefault(x => x.Start <= r.StartOffset);
            if (m.Chunk is null) continue;
            output.Add((m.Index, r.StartOffset, new StreamChunk(fromClient, content, m.Chunk.Packet, m.Chunk.Time)));
        }
    }

    // ---------- cipher suites ----------

    private static Suite? SuiteOf(int id) => id switch
    {
        0x1301 => new Suite(true, 16, HashAlgorithmName.SHA256, false),
        0x1302 => new Suite(true, 32, HashAlgorithmName.SHA384, false),
        0x1303 => new Suite(true, 32, HashAlgorithmName.SHA256, true),
        0xC02F or 0xC02B or 0x009C => new Suite(false, 16, HashAlgorithmName.SHA256, false),
        0xC030 or 0xC02C or 0x009D => new Suite(false, 32, HashAlgorithmName.SHA384, false),
        _ => null,
    };

    // ---------- TLS 1.3 ----------

    private static byte[] ExpandLabel(byte[] secret, string label, int length, HashAlgorithmName hash)
    {
        var full = Encoding.ASCII.GetBytes("tls13 " + label);
        var info = new byte[2 + 1 + full.Length + 1];
        info[0] = (byte)(length >> 8);
        info[1] = (byte)length;
        info[2] = (byte)full.Length;
        full.CopyTo(info, 3);
        return HKDF.Expand(hash, secret, length, info);
    }

    private static Func<Record, int, byte[]?> Tls13Opener(byte[]? secret, Suite suite)
    {
        if (secret is null) return (_, _) => null;
        var key = ExpandLabel(secret, "key", suite.KeyBytes, suite.Hash);
        var iv = ExpandLabel(secret, "iv", 12, suite.Hash);
        return (record, seq) =>
        {
            if (record.Fragment.Length < 17) return null;
            var nonce = (byte[])iv.Clone();
            for (var i = 0; i < 8; i++) nonce[11 - i] ^= (byte)((ulong)seq >> (8 * i));
            var header = new byte[] { 23, 3, 3, (byte)(record.Fragment.Length >> 8), (byte)record.Fragment.Length };
            return Open(key, nonce, record.Fragment[..^16], record.Fragment[^16..], header, suite.ChaCha);
        };
    }

    // ---------- TLS 1.2 (AES-GCM) ----------

    private sealed record KeyBlock(byte[] ClientKey, byte[] ServerKey, byte[] ClientIv, byte[] ServerIv);

    private static byte[] Prf(byte[] secret, string label, byte[] seed, int length, HashAlgorithmName hash)
    {
        var labelSeed = Encoding.ASCII.GetBytes(label).Concat(seed).ToArray();
        var result = new List<byte>();
        var a = labelSeed;
        while (result.Count < length)
        {
            a = HMACOf(hash, secret, a);
            result.AddRange(HMACOf(hash, secret, a.Concat(labelSeed).ToArray()));
        }
        return result.Take(length).ToArray();
    }

    private static byte[] HMACOf(HashAlgorithmName hash, byte[] key, byte[] data) =>
        hash == HashAlgorithmName.SHA384 ? HMACSHA384.HashData(key, data) : HMACSHA256.HashData(key, data);

    private static KeyBlock Tls12KeyBlock(byte[] master, byte[] clientRandom, byte[] serverRandom, Suite suite)
    {
        var block = Prf(master, "key expansion", serverRandom.Concat(clientRandom).ToArray(), 2 * suite.KeyBytes + 8, suite.Hash);
        var k = suite.KeyBytes;
        return new KeyBlock(block[..k], block[k..(2 * k)], block[(2 * k)..(2 * k + 4)], block[(2 * k + 4)..(2 * k + 8)]);
    }

    private static Func<Record, int, byte[]?> Tls12Opener(byte[] key, byte[] implicitIv) => (record, seq) =>
    {
        if (record.Fragment.Length < 8 + 16) return null;
        var nonce = implicitIv.Concat(record.Fragment[..8]).ToArray();
        var plainLength = record.Fragment.Length - 8 - 16;
        var aad = new byte[13];
        for (var i = 0; i < 8; i++) aad[7 - i] = (byte)((ulong)seq >> (8 * i));
        aad[8] = (byte)record.Type;
        aad[9] = (byte)(record.Version >> 8);
        aad[10] = (byte)record.Version;
        aad[11] = (byte)(plainLength >> 8);
        aad[12] = (byte)plainLength;
        return Open(key, nonce, record.Fragment[8..^16], record.Fragment[^16..], aad, chacha: false);
    };

    private static byte[]? Open(byte[] key, byte[] nonce, byte[] cipher, byte[] tag, byte[] aad, bool chacha)
    {
        var plain = new byte[cipher.Length];
        try
        {
            if (chacha)
            {
                if (!ChaCha20Poly1305.IsSupported) return null;
                using var c = new ChaCha20Poly1305(key);
                c.Decrypt(nonce, cipher, tag, plain, aad);
            }
            else
            {
                using var g = new AesGcm(key, 16);
                g.Decrypt(nonce, cipher, tag, plain, aad);
            }
            return plain;
        }
        catch (CryptographicException) { return null; }
    }

}
