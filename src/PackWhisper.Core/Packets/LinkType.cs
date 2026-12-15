namespace PackWhisper.Core.Packets;

/// <summary>
/// Link-layer header types (tcpdump.org/linktypes.html). Only the values PackWhisper
/// can decode are named; others are carried through as numbers and shown as raw data.
/// </summary>
public enum LinkType : uint
{
    /// <summary>BSD loopback: 4-byte address family in host byte order. Used by the Npcap Loopback Adapter.</summary>
    Null = 0,
    Ethernet = 1,
    Raw = 101,
    /// <summary>802.11 Wi-Fi frames without a capture header.</summary>
    Ieee80211 = 105,
    Radiotap = 127,
    BluetoothHciH4 = 187,
    UsbLinux = 189,
    UsbLinuxMmapped = 220,
    LinuxSll = 113,
    Loop = 108,
    Ipv4 = 228,
    Ipv6 = 229,
}
