using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>SIP (call setup for VoIP) and RTSP (control of streaming media): text messages with HTTP-like headers.</summary>
public sealed class SipRtspDissector : IProtocolDissector
{
    private static readonly string[] SipMethods = ["INVITE", "ACK", "BYE", "CANCEL", "REGISTER", "OPTIONS", "SUBSCRIBE", "NOTIFY", "MESSAGE", "INFO", "PRACK", "UPDATE", "REFER", "PUBLISH"];
    private static readonly string[] RtspMethods = ["DESCRIBE", "SETUP", "PLAY", "PAUSE", "TEARDOWN", "OPTIONS", "ANNOUNCE", "GET_PARAMETER", "SET_PARAMETER", "RECORD"];
    private static readonly string[] SipHeaders = ["Via", "From", "To", "Call-ID", "CSeq", "Contact", "Content-Type", "User-Agent"];
    private static readonly string[] RtspHeaders = ["CSeq", "Session", "Transport", "Content-Type", "User-Agent", "Public"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.sip-rtsp", "SIP / RTSP", BuiltInDissectors.Version, [ProtocolIds.UdpPayload, ProtocolIds.TcpPayload], Priority: 11);

    private static string? Kind(ReadOnlySpan<byte> d)
    {
        if (d.Length < 8 || d[0] < 'A' || d[0] > 'Z') return null;
        var line = Dx.FirstLine(d, 200);
        if (line.StartsWith("SIP/2.0 ", StringComparison.Ordinal) || (SipMethods.Any(m => line.StartsWith(m + " ", StringComparison.Ordinal)) && line.Contains(" SIP/2.0", StringComparison.Ordinal))) return "sip";
        if (line.StartsWith("RTSP/1.0 ", StringComparison.Ordinal) || (RtspMethods.Any(m => line.StartsWith(m + " ", StringComparison.Ordinal)) && line.Contains("rtsp://", StringComparison.Ordinal))) return "rtsp";
        return null;
    }

    public bool CanDissect(DissectionContext c) => Kind(c.Data) is not null;

    public DissectionResult Dissect(DissectionContext c)
    {
        var kind = Kind(c.Data)!;
        var id = kind == "sip" ? ProtocolIds.Sip : ProtocolIds.Rtsp;
        var shownHeaders = kind == "sip" ? SipHeaders : RtspHeaders;
        var text = Encoding.ASCII.GetString(c.Data.Slice(0, Math.Min(c.Length, 4096)));
        var lines = text.Split("\r\n");
        var fields = new List<ProtocolField> { new($"{kind}.line", lines[0], c.Offset, Math.Min(lines[0].Length, c.Length)) };
        var pos = lines[0].Length + 2;
        foreach (var line in lines.Skip(1))
        {
            if (line.Length == 0) break;
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                var name = line[..colon].Trim();
                var header = shownHeaders.FirstOrDefault(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
                if (header is not null) fields.Add(new($"{kind}.{header.ToLowerInvariant()}", line[(colon + 1)..].Trim(), c.Offset + Math.Min(pos, c.Length - 1), Math.Min(line.Length, Math.Max(1, c.Length - pos))));
            }
            pos += line.Length + 2;
        }

        return Dx.Done(c, id, kind == "sip" ? "SIP" : "RTSP", (kind == "sip" ? "SIP " : "RTSP ") + lines[0], fields);
    }
}

/// <summary>NTP (UDP 123): clock synchronisation. Shows version, mode, stratum, reference and the transmit timestamp.</summary>
public sealed class NtpDissector : IProtocolDissector
{
    private static readonly string[] Modes = ["reserved", "symmetric active", "symmetric passive", "client", "server", "broadcast", "control", "private"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ntp", "NTP", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && c.Length >= 48 && Dx.Port(c, 123) && (c.Data[0] >> 3 & 7) is >= 1 and <= 4 && (c.Data[0] & 7) is >= 1 and <= 5;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var version = d[0] >> 3 & 7;
        var mode = d[0] & 7;
        int stratum = d[1];
        var reference = stratum <= 1 ? Dx.Ascii(d.Slice(12, 4), 4).Trim('.') : $"{d[12]}.{d[13]}.{d[14]}.{d[15]}";
        var seconds = Dx.U32(d, 40);
        var transmit = seconds == 0 ? "not set" : new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToString("yyyy-MM-dd HH:mm:ss 'UTC'");
        var fields = new List<ProtocolField>
        {
            new("ntp.version", version.ToString(), c.Offset, 1),
            new("ntp.mode", $"{Modes[mode]} ({mode})", c.Offset, 1),
            new("ntp.stratum", stratum == 0 ? "0 (unspecified / kiss-o'-death)" : stratum == 1 ? "1 (primary reference clock)" : stratum.ToString(), c.Offset + 1, 1),
            new("ntp.poll", $"2^{(sbyte)d[2]} s", c.Offset + 2, 1),
            new("ntp.reference", reference, c.Offset + 12, 4),
            new("ntp.transmit", transmit, c.Offset + 40, 8),
        };
        return Dx.Done(c, ProtocolIds.Ntp, "NTP", $"NTP v{version} {Modes[mode]}, stratum {stratum}", fields);
    }
}

/// <summary>SNMP (UDP 161 and 162): device monitoring. Version 1 and 2c send the community string unencrypted.</summary>
public sealed class SnmpDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Pdus = new()
    {
        [0xA0] = "GetRequest", [0xA1] = "GetNextRequest", [0xA2] = "Response", [0xA3] = "SetRequest", [0xA4] = "Trap (v1)",
        [0xA5] = "GetBulkRequest", [0xA6] = "InformRequest", [0xA7] = "Trap (v2)", [0xA8] = "Report",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.snmp", "SNMP", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && c.Length >= 7 && Dx.Port(c, 161, 162) && c.Data[0] == 0x30;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var pos = 1;
        var fields = new List<ProtocolField>();
        var summary = "SNMP";
        if (Dx.BerLength(d, ref pos) >= 0 && pos + 2 < d.Length && d[pos] == 0x02)
        {
            pos++;
            var vl = Dx.BerLength(d, ref pos);
            if (vl == 1 && pos < d.Length)
            {
                var version = d[pos] switch { 0 => "v1", 1 => "v2c", 3 => "v3", _ => "?" };
                fields.Add(new("snmp.version", version, c.Offset + pos, 1));
                summary = "SNMP " + version;
                pos++;
                if (d[pos - 1] != 3 && pos < d.Length && d[pos] == 0x04)
                {
                    pos++;
                    var cl = Dx.BerLength(d, ref pos);
                    if (cl >= 0 && pos + cl < d.Length)
                    {
                        fields.Add(new("snmp.community", Encoding.ASCII.GetString(d.Slice(pos, cl)) + "  (sent in clear text)", c.Offset + pos, cl));
                        pos += cl;
                        if (pos < d.Length && Pdus.TryGetValue(d[pos], out var pdu))
                        {
                            fields.Add(new("snmp.pdu", pdu, c.Offset + pos, 1));
                            summary += " " + pdu;
                        }
                    }
                }
                else if (d[pos - 1] == 3) fields.Add(new("snmp.security", "SNMPv3: authentication and optional encryption", c.Offset + pos, 1));
            }
        }

        return Dx.Done(c, ProtocolIds.Snmp, "SNMP", summary, fields);
    }
}

/// <summary>Syslog (UDP 514): log messages starting with a priority number that encodes facility and severity.</summary>
public sealed class SyslogDissector : IProtocolDissector
{
    private static readonly string[] Severities = ["Emergency", "Alert", "Critical", "Error", "Warning", "Notice", "Informational", "Debug"];
    private static readonly string[] Facilities = ["kernel", "user", "mail", "daemon", "auth", "syslog", "lpr", "news", "uucp", "cron", "authpriv", "ftp", "ntp", "audit", "alert", "clock", "local0", "local1", "local2", "local3", "local4", "local5", "local6", "local7"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.syslog", "Syslog", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    private static int Priority(ReadOnlySpan<byte> d, out int end)
    {
        end = 0;
        if (d.Length < 4 || d[0] != '<') return -1;
        var v = 0;
        var i = 1;
        while (i < d.Length && i < 5 && d[i] is >= (byte)'0' and <= (byte)'9') v = v * 10 + d[i++] - '0';
        if (i >= d.Length || d[i] != '>' || i == 1 || v > 191) return -1;
        end = i + 1;
        return v;
    }

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && Dx.Port(c, 514) && Priority(c.Data, out _) >= 0;

    public DissectionResult Dissect(DissectionContext c)
    {
        var pri = Priority(c.Data, out var end);
        var facility = Facilities[Math.Min(pri / 8, Facilities.Length - 1)];
        var severity = Severities[pri % 8];
        var message = Dx.Ascii(c.Data[end..], 100);
        var fields = new List<ProtocolField>
        {
            new("syslog.priority", $"{pri} (facility {facility}, severity {severity})", c.Offset, end),
            new("syslog.message", message, c.Offset + end, c.Length - end),
        };
        return Dx.Done(c, ProtocolIds.Syslog, "Syslog", $"Syslog {severity} {facility}: {message}", fields);
    }
}

/// <summary>NetBIOS name service (UDP 137): the old Windows name lookup and name announcements on a local network.</summary>
public sealed class NetBiosNsDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.netbios-ns", "NetBIOS-NS", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && c.Length >= 12 && Dx.Port(c, 137);

    public static string DecodeName(ReadOnlySpan<byte> d, int pos, out int suffix)
    {
        suffix = -1;
        if (pos + 33 > d.Length || d[pos] != 32) return "?";
        var sb = new StringBuilder();
        for (var i = 0; i < 16; i++)
        {
            var hi = d[pos + 1 + i * 2] - 'A';
            var lo = d[pos + 2 + i * 2] - 'A';
            if (hi is < 0 or > 15 || lo is < 0 or > 15) return "?";
            sb.Append((char)((hi << 4) | lo));
        }

        suffix = sb[15];
        return sb.ToString(0, 15).TrimEnd();
    }

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var flags = Dx.U16(d, 2);
        var response = (flags & 0x8000) != 0;
        var opcode = flags >> 11 & 0xF;
        var opName = opcode switch { 0 => "query", 5 => "registration", 6 => "release", 7 => "wack", 8 => "refresh", _ => $"opcode {opcode}" };
        var fields = new List<ProtocolField>
        {
            new("nbns.transaction", Formatting.Hex(Dx.U16(d, 0), 4), c.Offset, 2),
            new("nbns.kind", $"{opName} {(response ? "response" : "request")}", c.Offset + 2, 2),
        };
        var summary = $"NetBIOS name {opName} {(response ? "response" : "request")}";
        if (Dx.U16(d, 4) > 0)
        {
            var name = DecodeName(d, 12, out var suffix);
            fields.Add(new("nbns.name", suffix >= 0 ? $"{name} <{suffix:x2}>" : name, c.Offset + 13, 32));
            summary += " " + name;
        }

        return Dx.Done(c, ProtocolIds.NetBiosNs, "NetBIOS-NS", summary, fields);
    }
}

/// <summary>MQTT (TCP 1883): publish/subscribe messaging used by IoT devices.</summary>
public sealed class MqttDissector : IProtocolDissector
{
    private static readonly string[] Types = ["?", "CONNECT", "CONNACK", "PUBLISH", "PUBACK", "PUBREC", "PUBREL", "PUBCOMP", "SUBSCRIBE", "SUBACK", "UNSUBSCRIBE", "UNSUBACK", "PINGREQ", "PINGRESP", "DISCONNECT"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.mqtt", "MQTT", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 9);

    private static bool Header(ReadOnlySpan<byte> d, out int type, out int remaining, out int headerLength)
    {
        type = d.Length > 0 ? d[0] >> 4 : 0;
        remaining = 0;
        headerLength = 1;
        if (type is < 1 or > 14) return false;
        var mult = 1;
        for (var i = 1; i < 5 && i < d.Length; i++)
        {
            remaining += (d[i] & 0x7F) * mult;
            mult *= 128;
            headerLength = i + 1;
            if ((d[i] & 0x80) == 0) return remaining + headerLength <= d.Length;
        }

        return false;
    }

    public bool CanDissect(DissectionContext c) => Dx.Tcp(c) && c.Length >= 2 && Dx.Port(c, 1883) && Header(c.Data, out _, out _, out _);

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        Header(d, out var type, out var remaining, out var hl);
        var fields = new List<ProtocolField> { new("mqtt.type", $"{Types[type]} ({type})", c.Offset, 1) };
        var summary = "MQTT " + Types[type];
        var body = d.Slice(hl, Math.Min(remaining, d.Length - hl));
        if (type == 1 && body.Length >= 10)
        {
            var nameLen = Dx.U16(body, 0);
            if (nameLen + 6 <= body.Length)
            {
                fields.Add(new("mqtt.protocol", $"{Dx.Ascii(body.Slice(2, nameLen))} level {body[2 + nameLen]}", c.Offset + hl + 2, nameLen));
                var p = 2 + nameLen + 4;
                if (p + 2 <= body.Length)
                {
                    var idLen = Dx.U16(body, p);
                    if (p + 2 + idLen <= body.Length)
                    {
                        var id = Dx.Ascii(body.Slice(p + 2, idLen));
                        fields.Add(new("mqtt.client_id", id, c.Offset + hl + p + 2, idLen));
                        summary += $" client {id}";
                    }
                }
            }
        }
        else if (type == 3 && body.Length >= 2)
        {
            var topicLen = Dx.U16(body, 0);
            if (topicLen + 2 <= body.Length)
            {
                var topic = Dx.Ascii(body.Slice(2, topicLen));
                fields.Add(new("mqtt.topic", topic, c.Offset + hl + 2, topicLen));
                fields.Add(new("mqtt.payload", $"{body.Length - 2 - topicLen} bytes", c.Offset + hl + 2 + topicLen, body.Length - 2 - topicLen));
                summary += " " + topic;
            }
        }

        return Dx.Done(c, ProtocolIds.Mqtt, "MQTT", summary, fields);
    }
}

/// <summary>CoAP (UDP 5683): a small HTTP-like protocol for constrained IoT devices.</summary>
public sealed class CoapDissector : IProtocolDissector
{
    private static readonly string[] Types = ["Confirmable", "Non-confirmable", "Acknowledgement", "Reset"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.coap", "CoAP", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && c.Length >= 4 && Dx.Port(c, 5683) && c.Data[0] >> 6 == 1 && (c.Data[0] & 0xF) <= 8;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var type = d[0] >> 4 & 3;
        var cls = d[1] >> 5;
        var detail = d[1] & 0x1F;
        var code = cls == 0
            ? detail switch { 0 => "Empty", 1 => "GET", 2 => "POST", 3 => "PUT", 4 => "DELETE", _ => $"0.{detail:00}" }
            : $"{cls}.{detail:00}";
        var fields = new List<ProtocolField>
        {
            new("coap.type", Types[type], c.Offset, 1),
            new("coap.code", code, c.Offset + 1, 1),
            new("coap.message_id", Dx.U16(d, 2).ToString(), c.Offset + 2, 2),
        };
        return Dx.Done(c, ProtocolIds.Coap, "CoAP", $"CoAP {Types[type]} {code}", fields);
    }
}

/// <summary>Modbus/TCP (TCP 502): industrial control. The protocol has no authentication or encryption.</summary>
public sealed class ModbusDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Functions = new()
    {
        [1] = "Read Coils", [2] = "Read Discrete Inputs", [3] = "Read Holding Registers", [4] = "Read Input Registers",
        [5] = "Write Single Coil", [6] = "Write Single Register", [15] = "Write Multiple Coils", [16] = "Write Multiple Registers",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.modbus", "Modbus/TCP", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Tcp(c) && c.Length >= 8 && Dx.Port(c, 502) && Dx.U16(c.Data, 2) == 0 && Dx.U16(c.Data, 4) == c.Length - 6;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var function = d[7] & 0x7F;
        var error = (d[7] & 0x80) != 0;
        var name = Functions.GetValueOrDefault(function, $"function {function}");
        var fields = new List<ProtocolField>
        {
            new("modbus.transaction", Dx.U16(d, 0).ToString(), c.Offset, 2),
            new("modbus.unit", d[6].ToString(), c.Offset + 6, 1),
            new("modbus.function", error ? $"{name} (error response)" : name, c.Offset + 7, 1),
        };
        return Dx.Done(c, ProtocolIds.Modbus, "Modbus/TCP", $"Modbus {name}" + (error ? " error" : ""), fields);
    }
}
