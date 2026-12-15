using PackWhisper.Core.Tracking;

namespace PackWhisper.Insights.Analysis;

public sealed record TlsFinding(string Severity, string Key);

public sealed record TlsCertificateView(
    string Subject, string Issuer, DateTimeOffset NotBefore, DateTimeOffset NotAfter, int DaysLeft, string KeyAlgorithm, int KeySize,
    string SignatureAlgorithm, bool SelfSigned, IReadOnlyList<string> Names, int ChainLength);

public sealed record TlsConnectionRow(
    string Connection, string Host, string Remote, string? Version, string? Cipher, IReadOnlyList<string> Alpn,
    TlsCertificateView? Certificate, IReadOnlyList<TlsFinding> Findings);

public sealed record TlsCount(string Name, int Count);

public sealed record TlsReportResult(IReadOnlyList<TlsConnectionRow> Rows, IReadOnlyList<TlsCount> Versions, IReadOnlyList<TlsCount> Ciphers, int ConnectionsWithFindings);

/// <summary>
/// Item 16: what the TLS connections of a capture negotiated (version, cipher suite) and which certificate the servers presented, with
/// plain warnings: old versions, weak ciphers, expired or soon-expiring, self-signed, short keys, a name that does not match.
/// Certificates are visible only before TLS 1.3, where the server sends them encrypted.
/// </summary>
public static class TlsReport
{
    public static TlsReportResult Build(AnalysisInput input)
    {
        var rows = new List<TlsConnectionRow>();
        foreach (var c in input.Connections)
        {
            if (c.TlsVersion is null && c.TlsServerName is null && c.TlsCertificate is null) continue;
            rows.Add(Row(input, c));
        }

        var versions = rows.Where(r => r.Version is not null).GroupBy(r => r.Version!).Select(g => new TlsCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToArray();
        var ciphers = rows.Where(r => r.Cipher is not null).GroupBy(r => r.Cipher!).Select(g => new TlsCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToArray();
        return new TlsReportResult(rows.OrderByDescending(r => r.Findings.Count(f => f.Severity != "note")).ThenBy(r => r.Host).ToArray(), versions, ciphers,
            rows.Count(r => r.Findings.Any(f => f.Severity is "warning" or "error")));
    }

    private static TlsConnectionRow Row(AnalysisInput input, Connection c)
    {
        var findings = new List<TlsFinding>();
        var version = c.TlsVersion;
        if (version is not null && (version.Contains("1.0", StringComparison.Ordinal) || version.Contains("1.1", StringComparison.Ordinal) || version.Contains("SSL", StringComparison.OrdinalIgnoreCase)))
            findings.Add(new("error", "oldVersion"));
        else if (version is not null && version.Contains("1.2", StringComparison.Ordinal)) findings.Add(new("chat", "tls12"));

        var cipher = c.TlsCipher;
        if (cipher is not null)
        {
            if (WeakCipher(cipher)) findings.Add(new("error", "weakCipher"));
            else if (cipher.StartsWith("TLS_RSA_WITH", StringComparison.Ordinal)) findings.Add(new("warning", "noForwardSecrecy"));
            else if (cipher.Contains("_CBC_", StringComparison.Ordinal)) findings.Add(new("note", "cbcCipher"));
        }

        TlsCertificateView? view = null;
        if (c.TlsCertificate is { } cert)
        {
            var left = (int)Math.Floor((cert.NotAfter - c.LastSeen).TotalDays);
            view = new TlsCertificateView(cert.Subject, cert.Issuer, cert.NotBefore, cert.NotAfter, left, cert.KeyAlgorithm, cert.KeySize, cert.SignatureAlgorithm, cert.SelfSigned, cert.Names, cert.ChainLength);
            if (left < 0) findings.Add(new("error", "expired"));
            else if (left < 14) findings.Add(new("warning", "expiresSoon"));
            if (cert.NotBefore > c.FirstSeen) findings.Add(new("warning", "notYetValid"));
            if (cert.SelfSigned) findings.Add(new("warning", "selfSigned"));
            if (cert.KeyAlgorithm.Contains("RSA", StringComparison.OrdinalIgnoreCase) && cert.KeySize is > 0 and < 2048) findings.Add(new("warning", "shortKey"));
            if (cert.SignatureAlgorithm.Contains("sha1", StringComparison.OrdinalIgnoreCase) || cert.SignatureAlgorithm.Contains("md5", StringComparison.OrdinalIgnoreCase)) findings.Add(new("warning", "weakSignature"));
            if (c.TlsServerName is { Length: > 0 } sni && !NameMatches(sni, cert)) findings.Add(new("warning", "nameMismatch"));
        }

        return new TlsConnectionRow(c.Key, input.Host(c), $"{AnalysisInput.RemoteAddress(c)}:{AnalysisInput.RemotePort(c)}", version, cipher, c.Alpn, view, findings);
    }

    public static bool WeakCipher(string name) =>
        new[] { "RC4", "_3DES", "_DES_", "NULL", "EXPORT", "_MD5", "anon" }.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the host name is covered by a certificate name (with one leading wildcard label) or its common name.</summary>
    public static bool NameMatches(string host, PackWhisper.Plugin.Abstractions.TlsCertificateInfo cert)
    {
        var names = cert.Names.ToList();
        var cn = cert.Subject.Split(',').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("CN=", StringComparison.OrdinalIgnoreCase));
        if (names.Count == 0 && cn is not null) names.Add(cn[3..]);
        foreach (var n in names)
        {
            if (string.Equals(n, host, StringComparison.OrdinalIgnoreCase)) return true;
            if (n.StartsWith("*.", StringComparison.Ordinal))
            {
                var dot = host.IndexOf('.');
                if (dot > 0 && string.Equals(host[(dot + 1)..], n[2..], StringComparison.OrdinalIgnoreCase)) return true;
            }
        }

        return false;
    }
}
