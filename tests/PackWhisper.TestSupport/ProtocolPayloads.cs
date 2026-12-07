using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace PackWhisper.TestSupport;

/// <summary>Builds application-layer payloads (DNS, TLS, DHCP, ARP, ICMP, QUIC) for dissector and tracking tests.</summary>
public static class ProtocolPayloads
{
    public static byte[] DnsName(string name)
    {
        var bytes = new List<byte>();
        foreach (var label in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(label));
        }

        bytes.Add(0);
        return bytes.ToArray();
    }

    public static byte[] DnsQuery(ushort id, string name, ushort type = 1)
    {
        var m = new List<byte>();
        m.AddRange(U16(id));
        m.AddRange(U16(0x0100)); // RD
        m.AddRange(U16(1));
        m.AddRange(U16(0));
        m.AddRange(U16(0));
        m.AddRange(U16(0));
        m.AddRange(DnsName(name));
        m.AddRange(U16(type));
        m.AddRange(U16(1));
        return m.ToArray();
    }

    /// <summary>Response with a CNAME (compressed pointer to the question) followed by A records.</summary>
    public static byte[] DnsResponse(ushort id, string name, int rcode = 0, string? cname = null, params string[] addresses)
    {
        var m = new List<byte>();
        m.AddRange(U16(id));
        m.AddRange(U16((ushort)(0x8180 | rcode)));
        m.AddRange(U16(1));
        m.AddRange(U16((ushort)(addresses.Length + (cname is null ? 0 : 1))));
        m.AddRange(U16(0));
        m.AddRange(U16(0));
        m.AddRange(DnsName(name));
        m.AddRange(U16(1));
        m.AddRange(U16(1));
        byte[] owner = [0xC0, 12]; // pointer to the question name
        var cnameOffset = -1;
        if (cname is not null)
        {
            m.AddRange(owner);
            m.AddRange(U16(5));
            m.AddRange(U16(1));
            m.AddRange(U32(300));
            var target = DnsName(cname);
            m.AddRange(U16((ushort)target.Length));
            cnameOffset = m.Count;
            m.AddRange(target);
        }

        foreach (var address in addresses)
        {
            var ip = IPAddress.Parse(address).GetAddressBytes();
            m.AddRange(cnameOffset >= 0 ? [0xC0, (byte)cnameOffset] : owner);
            m.AddRange(U16(ip.Length == 4 ? (ushort)1 : (ushort)28));
            m.AddRange(U16(1));
            m.AddRange(U32(60));
            m.AddRange(U16((ushort)ip.Length));
            m.AddRange(ip);
        }

        return m.ToArray();
    }

    /// <summary>TLS record containing a ClientHello with SNI, ALPN and supported_versions (TLS 1.3 + 1.2), padded to <paramref name="padTo"/>.</summary>
    public static byte[] TlsClientHello(string sni, string[]? alpn = null, int padTo = 0)
    {
        var ext = new List<byte>();
        // server_name
        var host = Encoding.ASCII.GetBytes(sni);
        var sn = new List<byte>();
        sn.AddRange(U16((ushort)(host.Length + 3)));
        sn.Add(0);
        sn.AddRange(U16((ushort)host.Length));
        sn.AddRange(host);
        Ext(ext, 0, sn.ToArray());
        // ALPN
        alpn ??= ["h2", "http/1.1"];
        var al = new List<byte>();
        foreach (var p in alpn)
        {
            al.Add((byte)p.Length);
            al.AddRange(Encoding.ASCII.GetBytes(p));
        }

        Ext(ext, 16, [.. U16((ushort)al.Count), .. al]);
        Ext(ext, 43, [6, 0x7A, 0x7A, 0x03, 0x04, 0x03, 0x03]); // GREASE, TLS 1.3, TLS 1.2
        if (padTo > 0) Ext(ext, 21, new byte[Math.Max(0, padTo)]); // padding extension (makes the hello span segments)

        var body = new List<byte>();
        body.AddRange(U16(0x0303));
        body.AddRange(new byte[32]);
        body.Add(0);
        byte[] suites = [0x0A, 0x0A, 0x13, 0x01, 0x13, 0x02, 0xC0, 0x2F];
        body.AddRange(U16((ushort)suites.Length));
        body.AddRange(suites);
        body.Add(1);
        body.Add(0);
        body.AddRange(U16((ushort)ext.Count));
        body.AddRange(ext);
        return Record(1, body.ToArray());
    }

    public static byte[] TlsServerHello(string? alpn = "h2")
    {
        var ext = new List<byte>();
        Ext(ext, 43, [0x03, 0x04]);
        if (alpn is not null) Ext(ext, 16, [.. U16((ushort)(alpn.Length + 1)), (byte)alpn.Length, .. Encoding.ASCII.GetBytes(alpn)]);
        var body = new List<byte>();
        body.AddRange(U16(0x0303));
        body.AddRange(new byte[32]);
        body.Add(0);
        body.AddRange(U16(0x1301));
        body.Add(0);
        body.AddRange(U16((ushort)ext.Count));
        body.AddRange(ext);
        var record = Record(2, body.ToArray());
        // followed by ChangeCipherSpec and an "encrypted" application data record, like a real TLS 1.3 server
        return [.. record, 0x14, 0x03, 0x03, 0x00, 0x01, 0x01, 0x17, 0x03, 0x03, 0x00, 0x04, 1, 2, 3, 4];
    }

    private static byte[] Record(byte handshakeType, byte[] body)
    {
        var hs = new List<byte> { handshakeType, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length };
        hs.AddRange(body);
        var record = new List<byte> { 22, 3, 1 };
        record.AddRange(U16((ushort)hs.Count));
        record.AddRange(hs);
        return record.ToArray();
    }

    private static void Ext(List<byte> target, ushort type, byte[] data)
    {
        target.AddRange(U16(type));
        target.AddRange(U16((ushort)data.Length));
        target.AddRange(data);
    }

    public static byte[] Dhcp(byte op, byte messageType, uint xid, string yourIp = "0.0.0.0", (byte Code, byte[] Value)[]? options = null)
    {
        var m = new byte[240];
        m[0] = op;
        m[1] = 1;
        m[2] = 6;
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(4), xid);
        IPAddress.Parse(yourIp).GetAddressBytes().CopyTo(m, 16);
        PacketBuilder.MacA.CopyTo(m, 28);
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(236), 0x63825363);
        var list = new List<byte>(m) { 53, 1, messageType };
        foreach (var (code, value) in options ?? [])
        {
            list.Add(code);
            list.Add((byte)value.Length);
            list.AddRange(value);
        }

        list.Add(255);
        return list.ToArray();
    }

    public static byte[] Arp(ushort op, string senderIp, byte[] senderMac, string targetIp, byte[] targetMac)
    {
        var m = new List<byte>();
        m.AddRange(U16(1));
        m.AddRange(U16(0x0800));
        m.Add(6);
        m.Add(4);
        m.AddRange(U16(op));
        m.AddRange(senderMac);
        m.AddRange(IPAddress.Parse(senderIp).GetAddressBytes());
        m.AddRange(targetMac);
        m.AddRange(IPAddress.Parse(targetIp).GetAddressBytes());
        return m.ToArray();
    }

    public static byte[] IcmpEcho(byte type, ushort id, ushort seq) => [type, 0, 0, 0, .. U16(id), .. U16(seq), .. "abcdefgh"u8.ToArray()];

    /// <summary>ICMP error quoting an IPv4 + UDP header sent to <paramref name="originalDst"/>.</summary>
    public static byte[] IcmpError(byte type, byte code, string originalSrc, string originalDst) =>
        [type, code, 0, 0, 0, 0, 0, 0, .. PacketBuilder.Ipv4(originalSrc, originalDst, 17, PacketBuilder.Udp(40000, 33434, []), ttl: 1)];

    public static byte[] QuicInitial(uint version = 1)
    {
        var p = new List<byte> { 0xC3 };
        p.AddRange(U32(version));
        p.Add(8);
        p.AddRange(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        p.Add(0);
        p.AddRange(new byte[40]);
        return p.ToArray();
    }

    public static byte[] Http(string text) => Encoding.ASCII.GetBytes(text.Replace("\n", "\r\n"));

    private static byte[] U16(ushort v) => [(byte)(v >> 8), (byte)v];

    private static byte[] U32(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
}
