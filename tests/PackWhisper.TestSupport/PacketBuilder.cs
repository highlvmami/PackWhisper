using System.Buffers.Binary;
using System.Net;
using PackWhisper.Core.Packets;

namespace PackWhisper.TestSupport;

/// <summary>Builds frames byte by byte so tests state exactly what is on the wire.</summary>
public static class PacketBuilder
{
    public static readonly byte[] MacA = [0x02, 0, 0, 0, 0, 0x0a];
    public static readonly byte[] MacB = [0x02, 0, 0, 0, 0, 0x0b];

    public static byte[] Ethernet(ushort etherType, byte[] payload, byte[]? src = null, byte[]? dst = null)
    {
        var frame = new byte[14 + payload.Length];
        (dst ?? MacB).CopyTo(frame, 0);
        (src ?? MacA).CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), etherType);
        payload.CopyTo(frame, 14);
        return frame;
    }

    public static byte[] Ipv4(string src, string dst, byte protocol, byte[] payload, byte ttl = 64, ushort flagsFragment = 0x4000)
    {
        var packet = new byte[20 + payload.Length];
        packet[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)packet.Length);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), flagsFragment);
        packet[8] = ttl;
        packet[9] = protocol;
        IPAddress.Parse(src).GetAddressBytes().CopyTo(packet, 12);
        IPAddress.Parse(dst).GetAddressBytes().CopyTo(packet, 16);
        payload.CopyTo(packet, 20);
        return packet;
    }

    public static byte[] Ipv6(string src, string dst, byte nextHeader, byte[] payload, byte hopLimit = 64)
    {
        var packet = new byte[40 + payload.Length];
        packet[0] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), (ushort)payload.Length);
        packet[6] = nextHeader;
        packet[7] = hopLimit;
        IPAddress.Parse(src).GetAddressBytes().CopyTo(packet, 8);
        IPAddress.Parse(dst).GetAddressBytes().CopyTo(packet, 24);
        payload.CopyTo(packet, 40);
        return packet;
    }

    public static byte[] Tcp(ushort srcPort, ushort dstPort, uint seq, uint ack, byte flags, byte[]? options = null,
        byte[]? payload = null, ushort window = 64240)
    {
        options ??= [];
        payload ??= [];
        var optionLength = (options.Length + 3) & ~3;
        var header = 20 + optionLength;
        var segment = new byte[header + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(segment, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(8), ack);
        segment[12] = (byte)((header / 4) << 4);
        segment[13] = flags;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(14), window);
        options.CopyTo(segment, 20);
        for (var i = 20 + options.Length; i < header; i++) segment[i] = 1; // NOP padding
        payload.CopyTo(segment, header);
        return segment;
    }

    public static byte[] Udp(ushort srcPort, ushort dstPort, byte[] payload)
    {
        var datagram = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(datagram, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(4), (ushort)datagram.Length);
        payload.CopyTo(datagram, 8);
        return datagram;
    }

    public static RawPacket Raw(byte[] data, LinkType linkType = LinkType.Ethernet, int secondsOffset = 0) =>
        new(DateTimeOffset.FromUnixTimeSeconds(1_767_225_600 + secondsOffset), linkType, data, data.Length);

    /// <summary>Packet at a millisecond offset, for RTT and response-time tests.</summary>
    public static RawPacket RawAt(byte[] data, double milliseconds, LinkType linkType = LinkType.Ethernet) =>
        new(DateTimeOffset.FromUnixTimeSeconds(1_767_225_600).AddTicks((long)(milliseconds * TimeSpan.TicksPerMillisecond)), linkType, data, data.Length);

    public static byte[] Ipv4Tcp(string src, string dst, ushort srcPort, ushort dstPort, uint seq, uint ack, byte flags,
        byte[]? payload = null, ushort window = 64240, byte[]? options = null) =>
        Ethernet(0x0800, Ipv4(src, dst, 6, Tcp(srcPort, dstPort, seq, ack, flags, options, payload, window)));

    public static byte[] Ipv4Udp(string src, string dst, ushort srcPort, ushort dstPort, byte[] payload) =>
        Ethernet(0x0800, Ipv4(src, dst, 17, Udp(srcPort, dstPort, payload)));

    public const byte Fin = 0x01, Syn = 0x02, Rst = 0x04, Psh = 0x08, Ack = 0x10;
}

public static class Fixtures
{
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "fixtures", name);
}
