using System.Buffers.Binary;
using System.Net;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Capture.Processes;

/// <summary>One row of the operating system's socket table: a local endpoint and its owning process.</summary>
public readonly record struct SocketOwner(string Transport, IPAddress LocalAddress, int LocalPort, int ProcessId);

/// <summary>
/// Parses the tables returned by the Windows IP Helper API
/// (<c>GetExtendedTcpTable</c> / <c>GetExtendedUdpTable</c> with the OWNER_PID classes).
///
/// Layout (all fields 32-bit, rows packed): a row count followed by the rows.
/// Ports are stored in network byte order in the low two bytes of a DWORD;
/// IPv4 addresses are the four address bytes in network order.
/// Kept separate from the P/Invoke so it can be unit tested on any OS.
/// </summary>
public static class SocketTable
{
    public const int Tcp4RowSize = 24;  // state, localAddr, localPort, remoteAddr, remotePort, pid
    public const int Tcp6RowSize = 56;  // localAddr[16], scope, localPort, remoteAddr[16], scope, remotePort, state, pid
    public const int Udp4RowSize = 12;  // localAddr, localPort, pid
    public const int Udp6RowSize = 28;  // localAddr[16], scope, localPort, pid

    public static List<SocketOwner> ParseTcp4(ReadOnlySpan<byte> table) =>
        Parse(table, Tcp4RowSize, row => new SocketOwner(ProtocolIds.Tcp, new IPAddress(row.Slice(4, 4)), Port(row[8..]), Pid(row[20..])));

    public static List<SocketOwner> ParseTcp6(ReadOnlySpan<byte> table) =>
        Parse(table, Tcp6RowSize, row => new SocketOwner(ProtocolIds.Tcp, V6(row[..16], row[16..]), Port(row[20..]), Pid(row[52..])));

    public static List<SocketOwner> ParseUdp4(ReadOnlySpan<byte> table) =>
        Parse(table, Udp4RowSize, row => new SocketOwner(ProtocolIds.Udp, new IPAddress(row[..4]), Port(row[4..]), Pid(row[8..])));

    public static List<SocketOwner> ParseUdp6(ReadOnlySpan<byte> table) =>
        Parse(table, Udp6RowSize, row => new SocketOwner(ProtocolIds.Udp, V6(row[..16], row[16..]), Port(row[20..]), Pid(row[24..])));

    private delegate SocketOwner RowParser(ReadOnlySpan<byte> row);

    private static List<SocketOwner> Parse(ReadOnlySpan<byte> table, int rowSize, RowParser parse)
    {
        var result = new List<SocketOwner>();
        if (table.Length < 4) return result;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        var rows = table[4..];
        for (var i = 0; i < count && (i + 1) * rowSize <= rows.Length; i++)
        {
            result.Add(parse(rows.Slice(i * rowSize, rowSize)));
        }

        return result;
    }

    private static int Port(ReadOnlySpan<byte> dword) => (dword[0] << 8) | dword[1];

    private static int Pid(ReadOnlySpan<byte> dword) => (int)BinaryPrimitives.ReadUInt32LittleEndian(dword);

    private static IPAddress V6(ReadOnlySpan<byte> address, ReadOnlySpan<byte> scope)
    {
        var scopeId = BinaryPrimitives.ReadUInt32LittleEndian(scope);
        return new IPAddress(address, scopeId);
    }
}
