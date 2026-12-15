using System.Net;

namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// A decoded application or network message. Dissectors add them to <see cref="PacketFacts.Messages"/>,
/// stream analyzers return them; Core wraps each in a <see cref="MessageEvent"/>.
/// </summary>
public interface IProtocolMessage
{
    NetEventKind Kind { get; }
}

// ---------------------------------------------------------------- DNS (B2)

public sealed record DnsQuestion(string Name, ushort Type, ushort Class)
{
    public string TypeName => DnsTypes.Name(Type);
}

/// <param name="Data">Decoded record data: an address for A/AAAA, a name for CNAME/NS/PTR, "10 mail.example" for MX ...</param>
public sealed record DnsRecord(string Name, ushort Type, ushort Class, uint Ttl, string Data)
{
    public string TypeName => DnsTypes.Name(Type);
    public IPAddress? Address => Type is DnsTypes.A or DnsTypes.Aaaa && IPAddress.TryParse(Data, out var ip) ? ip : null;
}

public sealed record DnsMessage(
    ushort TransactionId,
    bool IsResponse,
    int Opcode,
    int ResponseCode,
    bool Authoritative,
    bool Truncated,
    bool RecursionDesired,
    bool RecursionAvailable,
    IReadOnlyList<DnsQuestion> Questions,
    IReadOnlyList<DnsRecord> Answers,
    IReadOnlyList<DnsRecord> Authorities,
    IReadOnlyList<DnsRecord> Additionals) : IProtocolMessage
{
    public NetEventKind Kind => IsResponse ? NetEventKind.DnsResponse : NetEventKind.DnsQuery;
    public string ResponseCodeName => DnsTypes.ResponseCodeName(ResponseCode);
    public string? QueryName => Questions.Count > 0 ? Questions[0].Name : null;
}

/// <summary>DNS numbers from the IANA "Domain Name System (DNS) Parameters" registry.</summary>
public static class DnsTypes
{
    public const ushort A = 1, Ns = 2, Cname = 5, Soa = 6, Ptr = 12, Mx = 15, Txt = 16, Aaaa = 28, Srv = 33, Opt = 41, Https = 65;

    public static string Name(ushort type) => type switch
    {
        A => "A", Ns => "NS", Cname => "CNAME", Soa => "SOA", Ptr => "PTR", Mx => "MX", Txt => "TXT",
        Aaaa => "AAAA", Srv => "SRV", Opt => "OPT", Https => "HTTPS", 64 => "SVCB", 255 => "ANY",
        _ => "TYPE" + type,
    };

    public static string ResponseCodeName(int rcode) => rcode switch
    {
        0 => "NOERROR", 1 => "FORMERR", 2 => "SERVFAIL", 3 => "NXDOMAIN", 4 => "NOTIMP", 5 => "REFUSED",
        _ => "RCODE" + rcode,
    };
}

// ---------------------------------------------------------------- TLS (B3) and QUIC (B4)

/// <param name="IsClientHello">ClientHello (true) or ServerHello (false).</param>
/// <param name="Version">Negotiated/offered version as text, e.g. "TLS 1.3" (supported_versions extension wins over the legacy field).</param>
/// <param name="CipherSuites">Offered suites (ClientHello) or the selected one (ServerHello), as names when known.</param>
public sealed record TlsHello(
    bool IsClientHello,
    string Version,
    string? ServerName,
    IReadOnlyList<string> CipherSuites,
    IReadOnlyList<string> Alpn,
    IReadOnlyList<string> SupportedVersions,
    int Length) : IProtocolMessage
{
    public NetEventKind Kind => IsClientHello ? NetEventKind.TlsClientHello : NetEventKind.TlsServerHello;
}

/// <summary>Details of the first certificate of a server's chain (visible only before TLS 1.3, where it is encrypted).</summary>
public sealed record TlsCertificateInfo(
    string Subject,
    string Issuer,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    string KeyAlgorithm,
    int KeySize,
    string SignatureAlgorithm,
    bool SelfSigned,
    IReadOnlyList<string> Names,
    int ChainLength) : IProtocolMessage
{
    public NetEventKind Kind => NetEventKind.TlsCertificate;
}

/// <param name="Version">QUIC version from a long header, e.g. "QUIC v1" (RFC 9000); null for short headers.</param>
public sealed record QuicPacketInfo(string? Version, string PacketType, string? DestinationConnectionId) : IProtocolMessage
{
    public NetEventKind Kind => NetEventKind.QuicDetected;
}

// ---------------------------------------------------------------- HTTP (B5)

/// <param name="BodyPreview">First bytes of the body as text, only kept in memory for the screen (H3), never persisted.</param>
public sealed record HttpMessage(
    bool IsRequest,
    string? Method,
    string? Target,
    string Version,
    int? StatusCode,
    string? Reason,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    long BodyLength,
    string? BodyPreview) : IProtocolMessage
{
    public NetEventKind Kind => IsRequest ? NetEventKind.HttpRequest : NetEventKind.HttpResponse;

    public string? Header(string name) =>
        Headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}

// ---------------------------------------------------------------- ARP (B6), ICMP (B7), DHCP (B8)

public sealed record ArpMessage(int Operation, string SenderMac, IPAddress SenderIp, string TargetMac, IPAddress TargetIp) : IProtocolMessage
{
    public NetEventKind Kind => Operation == 2 ? NetEventKind.ArpReply : NetEventKind.ArpRequest;
    /// <summary>Gratuitous ARP: a host announcing its own address (sender IP = target IP).</summary>
    public bool IsGratuitous => SenderIp.Equals(TargetIp);
}

/// <param name="Identifier">Echo identifier (echo request/reply only).</param>
/// <param name="OriginalDestination">For errors: destination of the packet that caused the error (from the quoted header).</param>
public sealed record IcmpMessage(
    bool IsV6,
    int Type,
    int Code,
    string TypeName,
    string? CodeName,
    int? Identifier,
    int? SequenceNumber,
    IPAddress? OriginalDestination,
    int? OriginalProtocol) : IProtocolMessage
{
    public NetEventKind Kind => (IsV6, Type) switch
    {
        (false, 8) or (true, 128) => NetEventKind.IcmpEchoRequest,
        (false, 0) or (true, 129) => NetEventKind.IcmpEchoReply,
        (false, 11) or (true, 3) => NetEventKind.IcmpTimeExceeded,
        (false, 3) or (true, 1) => NetEventKind.IcmpDestinationUnreachable,
        _ => NetEventKind.IcmpOther,
    };
}

public sealed record DhcpMessage(
    int MessageType,
    string MessageTypeName,
    uint TransactionId,
    string ClientMac,
    IPAddress? ClientAddress,
    IPAddress? YourAddress,
    IPAddress? ServerIdentifier,
    IPAddress? SubnetMask,
    IReadOnlyList<IPAddress> Routers,
    IReadOnlyList<IPAddress> DnsServers,
    TimeSpan? LeaseTime,
    IPAddress? RequestedAddress,
    string? HostName) : IProtocolMessage
{
    public NetEventKind Kind => MessageType switch
    {
        1 => NetEventKind.DhcpDiscover,
        2 => NetEventKind.DhcpOffer,
        3 => NetEventKind.DhcpRequest,
        5 => NetEventKind.DhcpAck,
        _ => NetEventKind.DhcpOther,
    };
}
