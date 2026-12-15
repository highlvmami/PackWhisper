namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// Well-known protocol identifiers used to chain dissectors together.
/// A dissector announces the protocol of the bytes that follow its header
/// (<see cref="DissectionResult.NextProtocol"/>) and the pipeline picks the
/// dissector that claims that identifier.
/// </summary>
public static class ProtocolIds
{
    public const string Ethernet = "eth";
    public const string LinuxCooked = "sll";
    /// <summary>Raw IP link type: the version nibble decides between IPv4 and IPv6.</summary>
    public const string RawIp = "raw-ip";
    public const string Ipv4 = "ipv4";
    public const string Ipv6 = "ipv6";
    public const string Arp = "arp";
    public const string Icmp = "icmp";
    public const string Icmpv6 = "icmpv6";
    public const string Tcp = "tcp";
    public const string Udp = "udp";
    /// <summary>
    /// TCP / UDP payload. Application dissectors claim these and decide in <c>CanDissect</c> by port
    /// and by looking at the bytes, so e.g. TLS is found on any port. Nothing matching → "Data".
    /// </summary>
    public const string TcpPayload = "tcp.payload";
    public const string UdpPayload = "udp.payload";
    public const string Dns = "dns";
    public const string Dhcp = "dhcp";
    public const string Dhcpv6 = "dhcpv6";
    public const string Ssdp = "ssdp";
    public const string Smb = "smb";
    public const string Tls = "tls";
    public const string Quic = "quic";
    public const string Http = "http";
    public const string Ftp = "ftp";
    public const string Smtp = "smtp";
    public const string Imap = "imap";
    public const string Pop3 = "pop3";
    public const string Telnet = "telnet";
    public const string Tftp = "tftp";
    public const string Ssh = "ssh";
    public const string Sip = "sip";
    public const string Rtsp = "rtsp";
    public const string Ntp = "ntp";
    public const string Snmp = "snmp";
    public const string Syslog = "syslog";
    public const string NetBiosNs = "nbns";
    public const string Mqtt = "mqtt";
    public const string Coap = "coap";
    public const string Modbus = "modbus";
    public const string Bgp = "bgp";
    public const string Ospf = "ospf";
    public const string Vrrp = "vrrp";
    public const string Radius = "radius";
    public const string Kerberos = "kerberos";
    public const string Ldap = "ldap";
    public const string Gre = "gre";
    public const string Esp = "esp";
    public const string Ah = "ah";
    public const string WireGuard = "wireguard";
    public const string OpenVpn = "openvpn";
    public const string Vxlan = "vxlan";
    public const string Llc = "llc";
    public const string Stp = "stp";
    public const string Cdp = "cdp";
    public const string Lldp = "lldp";
    public const string Igmp = "igmp";
    public const string Radiotap = "radiotap";
    public const string Ieee80211 = "ieee80211";
    public const string BluetoothHci = "bluetooth-hci";
    public const string Usb = "usb";
    public const string Http2 = "http2";
    public const string Grpc = "grpc";
    public const string WebSocket = "websocket";
    /// <summary>Bytes no dissector understood. Shown as "unknown protocol" in the UI.</summary>
    public const string Data = "data";
}
