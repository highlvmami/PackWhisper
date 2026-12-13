using System.Buffers.Binary;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// SMB over TCP port 445 (file sharing on Windows networks). Every message starts with a four-byte NetBIOS
/// session header (length), then either the SMB2/3 header (0xFE 'S' 'M' 'B', 64 bytes) or the old SMB1 header
/// (0xFF 'S' 'M' 'B'). Only the headers are decoded; file contents stay as data.
/// </summary>
public sealed class Smb2Dissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("builtin.smb", "SMB", BuiltInDissectors.Version, [ProtocolIds.TcpPayload], Priority: 10);

    public bool CanDissect(DissectionContext context) =>
        context.Length >= 9 && (context.Facts.SourcePort == 445 || context.Facts.DestinationPort == 445)
        && context.Data[0] == 0 && context.Data[5] == (byte)'S' && context.Data[6] == (byte)'M' && context.Data[7] == (byte)'B'
        && (context.Data[4] == 0xFE || context.Data[4] == 0xFF);

    public static string CommandName(int command) => command switch
    {
        0 => "Negotiate", 1 => "Session Setup", 2 => "Logoff", 3 => "Tree Connect", 4 => "Tree Disconnect", 5 => "Create",
        6 => "Close", 7 => "Flush", 8 => "Read", 9 => "Write", 10 => "Lock", 11 => "Ioctl", 12 => "Cancel", 13 => "Echo",
        14 => "Query Directory", 15 => "Change Notify", 16 => "Query Info", 17 => "Set Info", 18 => "Oplock Break",
        _ => $"Command {command}",
    };

    public static string StatusName(uint status) => status switch
    {
        0x00000000 => "Success",
        0xC0000016 => "More processing required",
        0xC000006D => "Logon failure",
        0xC0000022 => "Access denied",
        0xC0000034 => "Object name not found",
        0xC00000BA => "File is a directory",
        _ => $"0x{status:x8}",
    };

    public DissectionResult Dissect(DissectionContext context)
    {
        var d = context.Data;
        var o = context.Offset;
        var fields = new List<ProtocolField> { new("smb.netbios.length", ((d[1] << 16) | (d[2] << 8) | d[3]).ToString(), o + 1, 3) };
        string summary;
        if (d[4] == 0xFF)
        {
            var cmd = d.Length > 8 ? d[8] : 0;
            fields.Add(new("smb.version", "SMB 1 (old, insecure)", o + 4, 4));
            fields.Add(new("smb.command", $"0x{cmd:x2}", o + 8, 1));
            summary = $"SMB1 command 0x{cmd:x2}";
        }
        else if (d.Length >= 4 + 64)
        {
            var h = d.Slice(4);
            int command = BinaryPrimitives.ReadUInt16LittleEndian(h.Slice(12));
            var status = BinaryPrimitives.ReadUInt32LittleEndian(h.Slice(8));
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(h.Slice(16));
            var messageId = BinaryPrimitives.ReadUInt64LittleEndian(h.Slice(24));
            var response = (flags & 1) != 0;
            fields.Add(new("smb.version", "SMB 2/3", o + 4, 4));
            fields.Add(new("smb.command", $"{CommandName(command)} ({command})", o + 16, 2));
            fields.Add(new("smb.direction", response ? "Response" : "Request", o + 20, 4));
            fields.Add(new("smb.status", StatusName(status), o + 12, 4));
            fields.Add(new("smb.message_id", messageId.ToString(), o + 28, 8));
            summary = $"SMB2 {CommandName(command)} {(response ? "Response" : "Request")}" + (response && status != 0 ? $" ({StatusName(status)})" : "");
        }
        else
        {
            fields.Add(new("smb.version", "SMB 2/3", o + 4, 4));
            summary = "SMB2 (header cut off)";
        }

        context.Facts.TopProtocol = ProtocolIds.Smb;
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Smb, "SMB", o, context.Length, context.Length, summary, fields));
    }
}
