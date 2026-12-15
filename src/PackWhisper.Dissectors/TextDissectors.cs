using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// Line-based text protocols (FTP, SMTP, IMAP, POP3). The first line is shown; credentials in login commands are
/// replaced with asterisks on screen.
/// </summary>
public sealed class LineProtocolDissector : IProtocolDissector
{
    private readonly string _id;
    private readonly string _name;
    private readonly int[] _ports;
    private readonly string[] _secrets;

    public LineProtocolDissector(string id, string name, int[] ports, string[] secretCommands)
    {
        _id = id;
        _name = name;
        _ports = ports;
        _secrets = secretCommands;
        Descriptor = new($"builtin.{id}", name, BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 9);
    }

    public static LineProtocolDissector Ftp() => new(ProtocolIds.Ftp, "FTP", [21], ["PASS", "ACCT"]);
    public static LineProtocolDissector Smtp() => new(ProtocolIds.Smtp, "SMTP", [25, 587], ["AUTH"]);
    public static LineProtocolDissector Imap() => new(ProtocolIds.Imap, "IMAP", [143], ["LOGIN", "AUTHENTICATE"]);
    public static LineProtocolDissector Pop3() => new(ProtocolIds.Pop3, "POP3", [110], ["PASS", "AUTH"]);

    public DissectorDescriptor Descriptor { get; }

    public bool CanDissect(DissectionContext c) => c.Length > 0 && Dx.Port(c, _ports) && Dx.Tcp(c) && LooksLikeText(c.Data);

    private static bool LooksLikeText(ReadOnlySpan<byte> d)
    {
        var n = Math.Min(d.Length, 64);
        for (var i = 0; i < n; i++) if (d[i] is < 9 or (> 13 and < 32) or > 126) return false;
        return true;
    }

    public DissectionResult Dissect(DissectionContext c)
    {
        var line = Dx.FirstLine(c.Data);
        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        // IMAP lines start with a tag ("a001 LOGIN user pass"): the command is the second word.
        var commandIndex = _id == ProtocolIds.Imap && parts.Length > 1 ? 1 : 0;
        var command = parts.Length > commandIndex ? parts[commandIndex].ToUpperInvariant() : "";
        var shown = line;
        if (_secrets.Contains(command) && parts.Length > commandIndex + 1)
            shown = string.Join(' ', parts.Take(commandIndex + 1)) + " ********";

        var isReply = line.Length >= 3 && char.IsDigit(line[0]) && char.IsDigit(line[1]) && char.IsDigit(line[2]);
        var kind = isReply ? "response" : "command";
        var fields = new List<ProtocolField> { new($"{_id}.{kind}", shown, c.Offset, Math.Min(line.Length, c.Length)) };

        // FTP passive mode: "227 Entering Passive Mode (192,0,2,1,195,80)" announces the data connection.
        if (_id == ProtocolIds.Ftp && line.StartsWith("227", StringComparison.Ordinal))
        {
            var open = line.IndexOf('(');
            var close = line.IndexOf(')');
            if (open > 0 && close > open)
            {
                var n = line.Substring(open + 1, close - open - 1).Split(',');
                if (n.Length == 6 && n.All(x => int.TryParse(x, out _)))
                    fields.Add(new("ftp.passive", $"{n[0]}.{n[1]}.{n[2]}.{n[3]} port {int.Parse(n[4]) * 256 + int.Parse(n[5])}", c.Offset, Math.Min(line.Length, c.Length)));
            }
        }

        return Dx.Done(c, _id, _name, $"{_name} {shown}", fields);
    }
}

/// <summary>Telnet (TCP 23): option negotiation is decoded; the terminal text itself is only counted, never shown.</summary>
public sealed class TelnetDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Commands = new()
    {
        [240] = "SE", [250] = "SB", [251] = "WILL", [252] = "WONT", [253] = "DO", [254] = "DONT", [255] = "IAC",
    };

    private static readonly Dictionary<int, string> Options = new()
    {
        [0] = "Binary", [1] = "Echo", [3] = "Suppress Go Ahead", [5] = "Status", [24] = "Terminal Type", [31] = "Window Size",
        [32] = "Terminal Speed", [33] = "Remote Flow Control", [34] = "Linemode", [35] = "X Display", [39] = "New Environment",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.telnet", "Telnet", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length > 0 && Dx.Tcp(c) && Dx.Port(c, 23);

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var fields = new List<ProtocolField>();
        var negotiations = new List<string>();
        var text = 0;
        for (var i = 0; i < d.Length; i++)
        {
            if (d[i] == 255 && i + 2 < d.Length && d[i + 1] >= 250)
            {
                var cmd = Commands.GetValueOrDefault(d[i + 1], d[i + 1].ToString());
                var opt = Options.GetValueOrDefault(d[i + 2], $"option {d[i + 2]}");
                negotiations.Add($"{cmd} {opt}");
                fields.Add(new("telnet.option", $"{cmd} {opt}", c.Offset + i, 3));
                i += 2;
            }
            else text++;
        }

        if (text > 0) fields.Add(new("telnet.data", $"{text} bytes of terminal text (not shown)", c.Offset, c.Length));
        var summary = negotiations.Count > 0 ? "Telnet " + string.Join(", ", negotiations.Take(3)) : $"Telnet data, {text} bytes";
        return Dx.Done(c, ProtocolIds.Telnet, "Telnet", summary, fields);
    }
}

/// <summary>TFTP (UDP 69): read and write requests, data, acknowledgements and errors of the Trivial File Transfer Protocol.</summary>
public sealed class TftpDissector : IProtocolDissector
{
    private static readonly string[] Opcodes = ["?", "Read request", "Write request", "Data", "Acknowledgement", "Error", "Option ack"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.tftp", "TFTP", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => Dx.Udp(c) && c.Length >= 4 && Dx.Port(c, 69) && c.Data[0] == 0 && c.Data[1] is >= 1 and <= 6;

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        int op = d[1];
        var fields = new List<ProtocolField> { new("tftp.opcode", $"{Opcodes[op]} ({op})", c.Offset, 2) };
        var summary = "TFTP " + Opcodes[op];
        if (op is 1 or 2)
        {
            var rest = d[2..];
            var end = rest.IndexOf((byte)0);
            if (end > 0)
            {
                var name = Encoding.ASCII.GetString(rest[..end]);
                fields.Add(new("tftp.filename", name, c.Offset + 2, end));
                summary += " " + name;
                var after = rest[(end + 1)..];
                var modeEnd = after.IndexOf((byte)0);
                if (modeEnd > 0) fields.Add(new("tftp.mode", Encoding.ASCII.GetString(after[..modeEnd]), c.Offset + 3 + end, modeEnd));
            }
        }
        else if (op is 3 or 4)
        {
            var block = Dx.U16(d, 2);
            fields.Add(new("tftp.block", block.ToString(), c.Offset + 2, 2));
            summary += $" block {block}";
            if (op == 3) fields.Add(new("tftp.data", $"{d.Length - 4} bytes", c.Offset + 4, d.Length - 4));
        }
        else if (op == 5 && d.Length > 4)
        {
            fields.Add(new("tftp.error", $"{Dx.U16(d, 2)}: {Dx.Ascii(d[4..])}", c.Offset + 2, d.Length - 2));
        }

        return Dx.Done(c, ProtocolIds.Tftp, "TFTP", summary, fields);
    }
}

/// <summary>SSH (TCP 22): the version banner and the unencrypted key-exchange message types. After NEWKEYS everything is encrypted.</summary>
public sealed class SshDissector : IProtocolDissector
{
    private static readonly Dictionary<int, string> Types = new()
    {
        [1] = "Disconnect", [2] = "Ignore", [5] = "Service request", [6] = "Service accept", [20] = "Key exchange init",
        [21] = "New keys", [30] = "Key exchange DH init", [31] = "Key exchange DH reply", [50] = "User auth request",
        [51] = "User auth failure", [52] = "User auth success", [90] = "Channel open", [94] = "Channel data",
    };

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ssh", "SSH", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 9);

    public bool CanDissect(DissectionContext c) => c.Length > 0 && Dx.Tcp(c) && (Dx.Port(c, 22) || Dx.StartsWith(c.Data, "SSH-"));

    public DissectionResult Dissect(DissectionContext c)
    {
        var d = c.Data;
        var fields = new List<ProtocolField>();
        string summary;
        if (Dx.StartsWith(d, "SSH-"))
        {
            var banner = Dx.FirstLine(d, 100);
            fields.Add(new("ssh.banner", banner, c.Offset, Math.Min(banner.Length, c.Length)));
            summary = "SSH " + banner;
        }
        else if (d.Length >= 6 && Dx.U32(d, 0) is > 0 and < 35000 && Types.ContainsKey(d[5]) && Dx.U32(d, 0) + 4 <= d.Length + 1)
        {
            fields.Add(new("ssh.length", Dx.U32(d, 0).ToString(), c.Offset, 4));
            fields.Add(new("ssh.message", $"{Types[d[5]]} ({d[5]})", c.Offset + 5, 1));
            summary = "SSH " + Types[d[5]];
        }
        else
        {
            fields.Add(new("ssh.encrypted", $"{d.Length} bytes", c.Offset, c.Length));
            summary = $"SSH encrypted data, {d.Length} bytes";
        }

        return Dx.Done(c, ProtocolIds.Ssh, "SSH", summary, fields);
    }
}
