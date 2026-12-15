using System.Security.Cryptography.X509Certificates;
using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// TLS record and handshake parsing (RFC 8446 / 5246; Kurose &amp; Ross 8.6). Only the
/// unencrypted handshake metadata is read: the ClientHello names the site (SNI), offers
/// cipher suites, protocols (ALPN, e.g. h2) and versions; the ServerHello picks one.
/// Everything after that is encrypted and stays opaque.
/// </summary>
public static class TlsParser
{
    public const int HandshakeRecord = 22;

    /// <summary>A TLS record header: content type, legacy version 3.x, length ≤ 2^14 + 2048.</summary>
    public static bool LooksLikeRecord(ReadOnlySpan<byte> d) =>
        d.Length >= 5 && d[0] is >= 20 and <= 24 && d[1] == 3 && d[2] <= 4 && Formatting.U16(d, 3) <= 18432;

    public static string ContentTypeName(int type) => type switch
    {
        20 => "Change Cipher Spec", 21 => "Alert", 22 => "Handshake", 23 => "Application Data", 24 => "Heartbeat", _ => $"Type {type}",
    };

    public static string HandshakeTypeName(int type) => type switch
    {
        1 => "Client Hello", 2 => "Server Hello", 4 => "New Session Ticket", 8 => "Encrypted Extensions", 11 => "Certificate",
        12 => "Server Key Exchange", 13 => "Certificate Request", 14 => "Server Hello Done", 15 => "Certificate Verify",
        16 => "Client Key Exchange", 20 => "Finished", _ => $"Handshake type {type}",
    };

    public static string VersionName(int version) => version switch
    {
        0x0300 => "SSL 3.0", 0x0301 => "TLS 1.0", 0x0302 => "TLS 1.1", 0x0303 => "TLS 1.2", 0x0304 => "TLS 1.3",
        _ when (version & 0x0F0F) == 0x0A0A => "GREASE",
        _ => Formatting.Hex(version, 4),
    };

    /// <summary>
    /// Parses a complete ClientHello (type 1) or ServerHello (type 2) handshake message body.
    /// <paramref name="body"/> starts after the 4-byte handshake header.
    /// </summary>
    /// <summary>Reads the first certificate of a TLS 1.2 Certificate message. Null when it cannot be parsed.</summary>
    public static TlsCertificateInfo? ParseCertificate(ReadOnlySpan<byte> body)
    {
        if (body.Length < 6) return null;
        var total = (body[0] << 16) | (body[1] << 8) | body[2];
        var first = (body[3] << 16) | (body[4] << 8) | body[5];
        if (first <= 0 || 6 + first > body.Length) return null;
        var chain = 0;
        for (var p = 3; p + 3 <= body.Length && p < 3 + total;)
        {
            var len = (body[p] << 16) | (body[p + 1] << 8) | body[p + 2];
            if (len <= 0 || p + 3 + len > body.Length) break;
            chain++;
            p += 3 + len;
        }

        try
        {
            using var cert = new X509Certificate2(body.Slice(6, first).ToArray());
            var names = new List<string>();
            foreach (var ext in cert.Extensions)
            {
                if (ext.Oid?.Value != "2.5.29.17") continue;
                // The text format differs by platform: "DNS Name=a.example" on Windows, "DNS:a.example" with OpenSSL.
                foreach (var token in ext.Format(true).Split(new[] { '\n', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var t = token.Trim();
                    if (t.StartsWith("DNS Name=", StringComparison.OrdinalIgnoreCase)) names.Add(t[9..].Trim());
                    else if (t.StartsWith("DNS:", StringComparison.OrdinalIgnoreCase)) names.Add(t[4..].Trim());
                }
            }

            var keyName = cert.PublicKey.Oid.FriendlyName ?? cert.PublicKey.Oid.Value ?? "?";
            var keySize = cert.PublicKey.GetRSAPublicKey()?.KeySize ?? cert.PublicKey.GetECDsaPublicKey()?.KeySize ?? 0;
            return new TlsCertificateInfo(cert.Subject, cert.Issuer, cert.NotBefore.ToUniversalTime(), cert.NotAfter.ToUniversalTime(), keyName, keySize,
                cert.SignatureAlgorithm.FriendlyName ?? cert.SignatureAlgorithm.Value ?? "?", cert.Subject == cert.Issuer, names.Take(20).ToArray(), Math.Max(chain, 1));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    public static TlsHello ParseHello(int handshakeType, ReadOnlySpan<byte> body)
    {
        var client = handshakeType == 1;
        var p = 0;
        var legacyVersion = Formatting.U16(body, p);
        p += 2 + 32; // version + random
        int sessionIdLength = body[p];
        p += 1 + sessionIdLength;
        var suites = new List<string>();
        if (client)
        {
            var suitesLength = Formatting.U16(body, p);
            p += 2;
            for (var i = 0; i + 1 < suitesLength; i += 2)
            {
                var suite = Formatting.U16(body, p + i);
                if ((suite & 0x0F0F) != 0x0A0A) suites.Add(CipherSuiteName(suite)); // skip GREASE values
            }

            p += suitesLength;
            int compressionLength = body[p];
            p += 1 + compressionLength;
        }
        else
        {
            suites.Add(CipherSuiteName(Formatting.U16(body, p)));
            p += 2 + 1; // cipher suite + compression method
        }

        string? sni = null;
        var alpn = new List<string>();
        var versions = new List<string>();
        if (p + 2 <= body.Length)
        {
            var extensionsEnd = Math.Min(body.Length, p + 2 + Formatting.U16(body, p));
            p += 2;
            while (p + 4 <= extensionsEnd)
            {
                var type = Formatting.U16(body, p);
                var length = Formatting.U16(body, p + 2);
                if (p + 4 + length > extensionsEnd) break;
                var ext = body.Slice(p + 4, length);
                switch (type)
                {
                    case 0 when client && ext.Length >= 5: // server_name: list length, type 0 (host_name), name length
                        sni = Encoding.ASCII.GetString(ext.Slice(5, Math.Min(Formatting.U16(ext, 3), ext.Length - 5)));
                        break;
                    case 16 when ext.Length >= 2: // application_layer_protocol_negotiation
                        for (var q = 2; q < ext.Length;)
                        {
                            int len = ext[q];
                            if (q + 1 + len > ext.Length) break;
                            alpn.Add(Encoding.ASCII.GetString(ext.Slice(q + 1, len)));
                            q += 1 + len;
                        }

                        break;
                    case 43 when client && ext.Length >= 1: // supported_versions (list)
                        for (var q = 1; q + 1 < ext.Length && q <= ext[0]; q += 2)
                        {
                            var name = VersionName(Formatting.U16(ext, q));
                            if (name != "GREASE") versions.Add(name);
                        }

                        break;
                    case 43 when !client && ext.Length == 2: // supported_versions (selected)
                        versions.Add(VersionName(Formatting.U16(ext, 0)));
                        break;
                }

                p += 4 + length;
            }
        }

        // TLS 1.3 keeps 0x0303 in the legacy field for compatibility; the real version is in supported_versions.
        var version = versions.Count > 0 ? (client ? versions.Max(StringComparer.Ordinal)! : versions[0]) : VersionName(legacyVersion);
        return new TlsHello(client, version, sni, suites, alpn, versions, body.Length + 4);
    }

    public static string CipherSuiteName(int suite) => suite switch
    {
        0x1301 => "TLS_AES_128_GCM_SHA256",
        0x1302 => "TLS_AES_256_GCM_SHA384",
        0x1303 => "TLS_CHACHA20_POLY1305_SHA256",
        0xC02B => "TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256",
        0xC02F => "TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256",
        0xC02C => "TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384",
        0xC030 => "TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384",
        0xCCA9 => "TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256",
        0xCCA8 => "TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256",
        0xC013 => "TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA",
        0xC014 => "TLS_ECDHE_RSA_WITH_AES_256_CBC_SHA",
        0x009C => "TLS_RSA_WITH_AES_128_GCM_SHA256",
        0x009D => "TLS_RSA_WITH_AES_256_GCM_SHA384",
        0x002F => "TLS_RSA_WITH_AES_128_CBC_SHA",
        0x0035 => "TLS_RSA_WITH_AES_256_CBC_SHA",
        0x00FF => "TLS_EMPTY_RENEGOTIATION_INFO_SCSV",
        _ => Formatting.Hex(suite, 4),
    };
}

/// <summary>
/// Per-packet TLS view: lists the records in the segment (a segment may hold several,
/// or only part of one). Hello details come from the stream analyzer, which also sees
/// hellos split across segments.
/// </summary>
public sealed class TlsDissector : IProtocolDissector
{
    private static readonly int[] TlsPorts = [443, 8443, 853, 993, 995, 465, 636, 5061];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.tls", "TLS", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 5);

    public bool CanDissect(DissectionContext context) =>
        TlsParser.LooksLikeRecord(context.Data)
        || (context.Length > 0 && (TlsPorts.Contains(context.Facts.SourcePort ?? 0) || TlsPorts.Contains(context.Facts.DestinationPort ?? 0)));

    public DissectionResult Dissect(DissectionContext context)
    {
        var d = context.Data;
        var o = context.Offset;
        var fields = new List<ProtocolField>();
        var names = new List<string>();
        var p = 0;
        while (p + 5 <= d.Length && TlsParser.LooksLikeRecord(d[p..]))
        {
            int type = d[p];
            var version = Formatting.U16(d, p + 1);
            var length = Formatting.U16(d, p + 3);
            var available = Math.Min(length, d.Length - p - 5);
            var name = TlsParser.ContentTypeName(type);
            if (type == TlsParser.HandshakeRecord && available >= 4 && length >= 4)
            {
                // Encrypted handshake messages (TLS 1.3 after ServerHello) look random; only name types 1/2 reliably.
                int hsType = d[p + 5];
                name = hsType is 1 or 2 ? TlsParser.HandshakeTypeName(hsType) : "Handshake";
            }

            names.Add(name + (available < length ? " (continues)" : ""));
            fields.Add(new("tls.record", $"{name}, {TlsParser.VersionName(version)}, length {length}", o + p, 5 + available,
                Children:
                [
                    new("tls.record.content_type", $"{TlsParser.ContentTypeName(type)} ({type})", o + p, 1),
                    new("tls.record.version", TlsParser.VersionName(version), o + p + 1, 2),
                    new("tls.record.length", length.ToString(), o + p + 3, 2),
                ]));
            p += 5 + available;
        }

        if (names.Count == 0)
        {
            // Middle of a record that started in an earlier segment.
            names.Add("Continuation Data");
            fields.Add(new("tls.continuation", $"{d.Length} bytes", o, d.Length));
        }

        context.Facts.TopProtocol = ProtocolIds.Tls;
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Tls, "TLS", o, context.Length, context.Length,
            string.Join(", ", names.Distinct()), fields));
    }
}

/// <summary>Stream analyzer for TLS hellos (B3): reassembles handshake bytes per direction.</summary>
public sealed class TlsStreamAnalyzer : IStreamAnalyzer
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.tls-stream", "TLS handshake", BuiltInDissectors.Version, [ProtocolIds.Tls]);

    public bool Accepts(ReadOnlySpan<byte> clientPrefix, int serverPort) =>
        clientPrefix.Length >= 1 && clientPrefix[0] == TlsParser.HandshakeRecord && (clientPrefix.Length < 2 || clientPrefix[1] == 3);

    public IStreamParser CreateParser() => new Parser();

    private sealed class Parser : IStreamParser
    {
        private const int Limit = 64 * 1024;
        private readonly Direction _client = new();
        private readonly Direction _server = new();

        // The server direction goes on after its hello until the certificate was read (or cannot be read: TLS 1.3, encrypted).
        public bool Done => (_client.Hello && _server.Hello && _server.CertificateDone) || _client.Failed || _server.Failed;

        public IReadOnlyList<IProtocolMessage> Feed(bool fromClient, ReadOnlySpan<byte> data)
        {
            var dir = fromClient ? _client : _server;
            if (dir.Failed || (dir.Hello && (fromClient || dir.CertificateDone))) return [];
            dir.Records.AddRange(data.ToArray());
            var result = new List<IProtocolMessage>();

            // 1. Cut complete records; append handshake record bodies to the handshake buffer.
            var buffer = dir.Records;
            var p = 0;
            while (buffer.Count - p >= 5)
            {
                if (buffer[p + 1] != 3)
                {
                    dir.Failed = true;
                    return result;
                }

                var length = (buffer[p + 3] << 8) | buffer[p + 4];
                if (buffer.Count - p - 5 < length) break;
                if (buffer[p] == TlsParser.HandshakeRecord) dir.Handshake.AddRange(buffer.GetRange(p + 5, length));
                else if (buffer[p] == 20 || buffer[p] == 23) dir.Encrypted = true; // after this, handshake is encrypted
                p += 5 + length;
            }

            buffer.RemoveRange(0, p);

            // 2. Parse complete handshake messages until the hello.
            var hs = dir.Handshake;
            while (!dir.CertificateDone && hs.Count >= 4)
            {
                var length = (hs[1] << 16) | (hs[2] << 8) | hs[3];
                if (hs.Count - 4 < length) break;
                int type = hs[0];
                if (!dir.Hello && type is 1 or 2)
                {
                    try
                    {
                        var hello = TlsParser.ParseHello(type, hs.GetRange(4, length).ToArray());
                        result.Add(hello);
                        // TLS 1.3 sends the certificate encrypted, so there is nothing more to read.
                        if (type == 2 && hello.Version.Contains("1.3", StringComparison.Ordinal)) dir.CertificateDone = true;
                    }
                    catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
                    {
                        dir.Failed = true;
                    }

                    dir.Hello = true;
                    if (type == 1) dir.CertificateDone = true;
                }
                else if (dir.Hello && type == 11)
                {
                    if (TlsParser.ParseCertificate(hs.GetRange(4, length).ToArray()) is { } info) result.Add(info);
                    dir.CertificateDone = true;
                }
                else if (dir.Hello && type == 14) dir.CertificateDone = true; // ServerHelloDone: no certificate came

                hs.RemoveRange(0, 4 + length);
            }

            if (dir.Encrypted && dir.Hello) dir.CertificateDone = true;

            if (dir.Records.Count + dir.Handshake.Count > Limit) dir.Failed = true;
            return result;
        }

        private sealed class Direction
        {
            public List<byte> Records { get; } = new();
            public List<byte> Handshake { get; } = new();
            public bool Hello { get; set; }
            public bool CertificateDone { get; set; }
            public bool Failed { get; set; }
            public bool Encrypted { get; set; }
        }
    }
}
