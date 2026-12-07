using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PackWhisper.Capture.Processes;

/// <summary>Reads the socket → process tables through the Windows IP Helper API (A5).</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsSocketTables
{
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("iphlpapi.dll", SetLastError = false)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int addressFamily, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = false)]
    private static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, int addressFamily, int tableClass, uint reserved);

    public static List<SocketOwner> ReadAll()
    {
        var result = new List<SocketOwner>(512);
        result.AddRange(SocketTable.ParseTcp4(Read(true, AddressFamily.InterNetwork)));
        result.AddRange(SocketTable.ParseTcp6(Read(true, AddressFamily.InterNetworkV6)));
        result.AddRange(SocketTable.ParseUdp4(Read(false, AddressFamily.InterNetwork)));
        result.AddRange(SocketTable.ParseUdp6(Read(false, AddressFamily.InterNetworkV6)));
        return result;
    }

    private static byte[] Read(bool tcp, AddressFamily family)
    {
        var size = 0;
        var af = (int)family;
        Call(IntPtr.Zero, ref size);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            size += 4096; // the table can grow between the two calls
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var rc = Call(buffer, ref size);
                if (rc == 0)
                {
                    var bytes = new byte[size];
                    Marshal.Copy(buffer, bytes, 0, size);
                    return bytes;
                }

                if (rc != ErrorInsufficientBuffer) return [];
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return [];

        uint Call(IntPtr table, ref int s) => tcp
            ? GetExtendedTcpTable(table, ref s, false, af, TcpTableOwnerPidAll, 0)
            : GetExtendedUdpTable(table, ref s, false, af, UdpTableOwnerPid, 0);
    }
}
