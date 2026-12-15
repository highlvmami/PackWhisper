using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// 802.3 frames with a length field instead of an EtherType carry an LLC header (DSAP, SSAP, control).
/// Spanning tree uses SAP 0x42; Cisco Discovery Protocol uses a SNAP header.
/// </summary>
public sealed class LlcDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.llc", "LLC", BuiltInDissectors.Version, [ProtocolIds.Llc], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 3;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var fields = new List<ProtocolField>
        {
            new("llc.dsap", Formatting.Hex(d[0], 2), c.Offset, 1),
            new("llc.ssap", Formatting.Hex(d[1], 2), c.Offset + 1, 1),
            new("llc.control", Formatting.Hex(d[2], 2), c.Offset + 2, 1),
        };
        if (d[0] == 0x42 && d[1] == 0x42)
            return new DissectionResult(new ProtocolLayer(ProtocolIds.Llc, "LLC", c.Offset, 3, c.Length, "LLC (spanning tree)", fields), ProtocolIds.Stp, c.Offset + 3, c.Length - 3);
        if (d[0] == 0xAA && d[1] == 0xAA && c.Length >= 8)
        {
            var oui = $"{d[3]:x2}:{d[4]:x2}:{d[5]:x2}";
            var pid = Dx.U16(d, 6);
            fields.Add(new("llc.snap", $"OUI {oui}, protocol {Formatting.Hex(pid, 4)}", c.Offset + 3, 5));
            var next = oui == "00:00:0c" && pid == 0x2000 ? ProtocolIds.Cdp : null;
            var layer = new ProtocolLayer(ProtocolIds.Llc, "LLC", c.Offset, 8, c.Length, "LLC SNAP", fields);
            return next is null ? DissectionResult.Final(layer) : new DissectionResult(layer, next, c.Offset + 8, c.Length - 8);
        }

        return Dx.Done(c, ProtocolIds.Llc, "LLC", $"LLC SAP {Formatting.Hex(d[0], 2)}", fields);
    }
}

/// <summary>Spanning Tree Protocol: switches agree on one loop-free path through the network.</summary>
public sealed class StpDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.stp", "STP", BuiltInDissectors.Version, [ProtocolIds.Stp], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 4 && c.Data[0] == 0 && c.Data[1] == 0;

    private static string BridgeId(ReadOnlySpan<byte> d, int o) => $"priority {Dx.U16(d, o) & 0xF000}, {Dx.Mac(d, o + 2)}";

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var version = d[2];
        var type = d[3];
        var kind = type switch { 0x00 => "Configuration", 0x80 => "Topology change notification", 0x02 => "Rapid STP", _ => $"type {type:x2}" };
        var fields = new List<ProtocolField> { new("stp.type", $"{kind} (version {version})", c.Offset + 2, 2) };
        if (type != 0x80 && d.Length >= 35)
        {
            fields.Add(new("stp.root", BridgeId(d, 5), c.Offset + 5, 8));
            fields.Add(new("stp.path_cost", Dx.U32(d, 13).ToString(), c.Offset + 13, 4));
            fields.Add(new("stp.bridge", BridgeId(d, 17), c.Offset + 17, 8));
            fields.Add(new("stp.hello_time", $"{Dx.U16(d, 27) / 256.0:0.#} s", c.Offset + 27, 2));
            fields.Add(new("stp.flags", (d[4] & 1) != 0 ? "topology change" : "none", c.Offset + 4, 1));
        }

        return Dx.Done(c, ProtocolIds.Stp, "STP", "STP " + kind, fields);
    }
}

/// <summary>Cisco Discovery Protocol: Cisco devices tell their neighbours who they are.</summary>
public sealed class CdpDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Tlvs = new() { [1] = "device", [3] = "port", [5] = "software", [6] = "platform" };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.cdp", "CDP", BuiltInDissectors.Version, [ProtocolIds.Cdp], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 4;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var fields = new List<ProtocolField> { new("cdp.version", d[0].ToString(), c.Offset, 1), new("cdp.ttl", $"{d[1]} s", c.Offset + 1, 1) };
        string? device = null;
        var pos = 4;
        while (pos + 4 <= d.Length)
        {
            var type = Dx.U16(d, pos);
            var len = Dx.U16(d, pos + 2);
            if (len < 4 || pos + len > d.Length) break;
            if (Tlvs.TryGetValue(type, out var name))
            {
                var value = Dx.Ascii(d.Slice(pos + 4, len - 4), 120);
                fields.Add(new($"cdp.{name}", value, c.Offset + pos + 4, len - 4));
                if (type == 1) device = value;
            }

            pos += len;
        }

        return Dx.Done(c, ProtocolIds.Cdp, "CDP", "CDP " + (device ?? "announcement"), fields);
    }
}

/// <summary>LLDP (EtherType 0x88CC): the vendor-neutral version of CDP; devices announce name, port and capabilities.</summary>
public sealed class LldpDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.lldp", "LLDP", BuiltInDissectors.Version, [ProtocolIds.Lldp], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 8;

    private static string Id(ReadOnlySpan<byte> v)
    {
        if (v.Length < 2) return "?";
        return v[0] == 4 && v.Length == 7 ? Dx.Mac(v, 1) : Dx.Ascii(v[1..], 60);
    }

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var fields = new List<ProtocolField>();
        string? system = null;
        var pos = 0;
        while (pos + 2 <= d.Length)
        {
            var header = Dx.U16(d, pos);
            var type = header >> 9;
            var len = header & 0x1FF;
            if (type == 0 || pos + 2 + len > d.Length) break;
            var v = d.Slice(pos + 2, len);
            var o = c.Offset + pos + 2;
            switch (type)
            {
                case 1: fields.Add(new("lldp.chassis", Id(v), o, len)); break;
                case 2: fields.Add(new("lldp.port", Id(v), o, len)); break;
                case 3 when len == 2: fields.Add(new("lldp.ttl", $"{Dx.U16(v, 0)} s", o, 2)); break;
                case 4: fields.Add(new("lldp.port_description", Dx.Ascii(v, 100), o, len)); break;
                case 5: system = Dx.Ascii(v, 100); fields.Add(new("lldp.system_name", system, o, len)); break;
                case 6: fields.Add(new("lldp.system_description", Dx.Ascii(v, 150), o, len)); break;
            }

            pos += 2 + len;
        }

        return Dx.Done(c, ProtocolIds.Lldp, "LLDP", "LLDP " + (system ?? "announcement"), fields);
    }
}

/// <summary>IGMP (IP protocol 2): hosts tell the router which multicast groups they want to receive.</summary>
public sealed class IgmpDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.igmp", "IGMP", BuiltInDissectors.Version, [ProtocolIds.Igmp], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 8;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var type = d[0] switch { 0x11 => "Membership query", 0x12 => "Membership report (v1)", 0x16 => "Membership report (v2)", 0x17 => "Leave group", 0x22 => "Membership report (v3)", _ => $"type {d[0]:x2}" };
        var fields = new List<ProtocolField> { new("igmp.type", type, c.Offset, 1) };
        var summary = "IGMP " + type;
        if (d[0] != 0x22)
        {
            var group = $"{d[4]}.{d[5]}.{d[6]}.{d[7]}";
            fields.Add(new("igmp.group", group, c.Offset + 4, 4));
            if (group != "0.0.0.0") summary += " " + group;
        }

        return Dx.Done(c, ProtocolIds.Igmp, "IGMP", summary, fields);
    }
}

/// <summary>Radiotap (link type 127): the capture header Wi-Fi cards add in front of every 802.11 frame. It is skipped.</summary>
public sealed class RadiotapDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.radiotap", "Radiotap", BuiltInDissectors.Version, [ProtocolIds.Radiotap], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 8 && c.Data[0] == 0;

    public DissectionResult Dissect(DissectionContext c)
    {
        var length = Dx.U16Le(c.Data, 2);
        var layer = new ProtocolLayer(ProtocolIds.Radiotap, "Radiotap", c.Offset, Math.Min(length, c.Length), c.Length, "Radiotap capture header",
            [new("radiotap.length", $"{length} bytes", c.Offset + 2, 2)]);
        return length < c.Length ? new DissectionResult(layer, ProtocolIds.Ieee80211, c.Offset + length, c.Length - length) : DissectionResult.Final(layer);
    }
}

/// <summary>Wi-Fi (802.11) frames: beacons, probes, authentication, data. Data is usually encrypted, so only headers are shown.</summary>
public sealed class Ieee80211Dissector : IProtocolDissector
{
    private static readonly string[] Management = ["Association request", "Association response", "Reassociation request", "Reassociation response", "Probe request", "Probe response", "Timing advertisement", "Reserved", "Beacon", "ATIM", "Disassociation", "Authentication", "Deauthentication", "Action", "Action no ack", "Reserved"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ieee80211", "802.11", BuiltInDissectors.Version, [ProtocolIds.Ieee80211], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 10 && (c.Data[0] & 3) == 0;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var type = d[0] >> 2 & 3;
        var subtype = d[0] >> 4;
        var flags = d[1];
        var fields = new List<ProtocolField>();
        string summary;
        if (type == 0)
        {
            var name = Management[subtype];
            summary = "802.11 " + name;
            fields.Add(new("wlan.type", $"Management: {name}", c.Offset, 2));
            if (d.Length >= 24)
            {
                fields.Add(new("wlan.destination", Dx.Mac(d, 4), c.Offset + 4, 6));
                fields.Add(new("wlan.source", Dx.Mac(d, 10), c.Offset + 10, 6));
                fields.Add(new("wlan.bssid", Dx.Mac(d, 16), c.Offset + 16, 6));
            }

            if (subtype is 8 or 5 && d.Length >= 36)
            {
                fields.Add(new("wlan.beacon_interval", $"{Dx.U16Le(d, 32) * 1.024:0} ms", c.Offset + 32, 2));
                var pos = 36;
                while (pos + 2 <= d.Length && pos + 2 + d[pos + 1] <= d.Length)
                {
                    var tag = d[pos];
                    var len = d[pos + 1];
                    if (tag == 0) { var ssid = len == 0 ? "(hidden)" : Encoding.UTF8.GetString(d.Slice(pos + 2, len)); fields.Add(new("wlan.ssid", ssid, c.Offset + pos + 2, len)); summary += " " + ssid; }
                    else if (tag == 3 && len == 1) fields.Add(new("wlan.channel", d[pos + 2].ToString(), c.Offset + pos + 2, 1));
                    else if (tag == 48) fields.Add(new("wlan.security", "WPA2/WPA3 (RSN)", c.Offset + pos + 2, len));
                    pos += 2 + len;
                }
            }
            else if (subtype is 4 && d.Length >= 26 && d[24] == 0)
            {
                var len = d[25];
                if (26 + len <= d.Length) { var ssid = len == 0 ? "(any network)" : Encoding.UTF8.GetString(d.Slice(26, len)); fields.Add(new("wlan.ssid", ssid, c.Offset + 26, len)); summary += " " + ssid; }
            }
            else if (subtype is 10 or 12 && d.Length >= 26) fields.Add(new("wlan.reason", $"code {Dx.U16Le(d, 24)}", c.Offset + 24, 2));
        }
        else if (type == 1)
        {
            var name = subtype switch { 8 => "Block ack request", 9 => "Block ack", 11 => "RTS", 12 => "CTS", 13 => "ACK", _ => $"subtype {subtype}" };
            summary = "802.11 " + name;
            fields.Add(new("wlan.type", "Control: " + name, c.Offset, 2));
        }
        else
        {
            var name = subtype switch { 0 => "Data", 4 => "Null (power save)", 8 => "QoS data", 12 => "QoS null", _ => $"subtype {subtype}" };
            summary = "802.11 " + name + ((flags & 0x40) != 0 ? " (encrypted)" : "");
            fields.Add(new("wlan.type", "Data: " + name, c.Offset, 2));
            if (d.Length >= 22) { fields.Add(new("wlan.receiver", Dx.Mac(d, 4), c.Offset + 4, 6)); fields.Add(new("wlan.transmitter", Dx.Mac(d, 10), c.Offset + 10, 6)); }
        }

        fields.Add(new("wlan.protected", (flags & 0x40) != 0 ? "yes (encrypted)" : "no", c.Offset + 1, 1));
        return Dx.Done(c, ProtocolIds.Ieee80211, "802.11", summary, fields);
    }
}

/// <summary>Bluetooth HCI (link type 187): the commands, events and data between a computer and its Bluetooth controller.</summary>
public sealed class BluetoothHciDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Events = new()
    {
        [0x03] = "Connection Complete", [0x05] = "Disconnection Complete", [0x0E] = "Command Complete", [0x0F] = "Command Status",
        [0x13] = "Number of Completed Packets", [0x3E] = "LE Meta event", [0x2F] = "Extended Inquiry Result",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.bluetooth-hci", "Bluetooth HCI", BuiltInDissectors.Version, [ProtocolIds.BluetoothHci], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 4 && c.Data[0] is >= 1 and <= 4;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        string summary;
        var fields = new List<ProtocolField>();
        switch (d[0])
        {
            case 1:
                var op = Dx.U16Le(d, 1);
                summary = $"HCI command group {op >> 10}, code 0x{op & 0x3FF:x3}, {d[3]} parameter bytes";
                fields.Add(new("bthci.command", $"opcode 0x{op:x4} (group {op >> 10})", c.Offset + 1, 2));
                break;
            case 4:
                var name = Events.GetValueOrDefault(d[1], $"event 0x{d[1]:x2}");
                summary = "HCI event " + name;
                fields.Add(new("bthci.event", name, c.Offset + 1, 1));
                break;
            case 2:
                var handle = Dx.U16Le(d, 1) & 0xFFF;
                summary = $"HCI data (ACL) for connection {handle}, {Math.Max(0, d.Length - 5)} bytes";
                fields.Add(new("bthci.acl", $"connection {handle}", c.Offset + 1, 2));
                break;
            default:
                summary = "HCI voice data (SCO)";
                break;
        }

        return Dx.Done(c, ProtocolIds.BluetoothHci, "Bluetooth HCI", summary, fields);
    }
}

/// <summary>USB (Linux usbmon, link types 189 and 220): one line per request on the bus.</summary>
public sealed class UsbDissector : IProtocolDissector
{
    private static readonly string[] Transfers = ["Isochronous", "Interrupt", "Control", "Bulk"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.usb", "USB", BuiltInDissectors.Version, [ProtocolIds.Usb], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length >= 40 && c.Data[8] is (byte)'S' or (byte)'C' or (byte)'E' && c.Data[9] <= 3;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var kind = d[8] switch { (byte)'S' => "submit", (byte)'C' => "complete", _ => "error" };
        var transfer = Transfers[d[9]];
        var input = (d[10] & 0x80) != 0 ? "IN" : "OUT";
        var length = Dx.U32Le(d, 36);
        var fields = new List<ProtocolField>
        {
            new("usb.event", kind, c.Offset + 8, 1),
            new("usb.transfer", transfer, c.Offset + 9, 1),
            new("usb.endpoint", $"{d[10] & 0x7F} {input}", c.Offset + 10, 1),
            new("usb.device", d[11].ToString(), c.Offset + 11, 1),
            new("usb.bus", Dx.U16Le(d, 12).ToString(), c.Offset + 12, 2),
            new("usb.data_length", length.ToString(), c.Offset + 36, 4),
        };
        return Dx.Done(c, ProtocolIds.Usb, "USB", $"USB {transfer} {kind} device {d[11]} endpoint {d[10] & 0x7F} {input}, {length} bytes", fields);
    }
}
