using PackWhisper.Plugin.Abstractions;

namespace ExampleDissector;

/// <summary>
/// Decodes an invented protocol: UDP port 7777, a 4 byte header
/// (version, message type, 16 bit sequence number) followed by free text.
/// Replace the port, the header layout and the field names with your own protocol.
/// </summary>
public sealed class MyProtocolDissector : IProtocolDissector
{
    public const int Port = 7777;
    private const int HeaderLength = 4;

    public DissectorDescriptor Descriptor { get; } =
        new("example.myproto", "MyProto", "1.0.0", Protocols: [ProtocolIds.UdpPayload], Priority: 0);

    public bool CanDissect(DissectionContext context) =>
        context.Length >= HeaderLength
        && (context.Facts.SourcePort == Port || context.Facts.DestinationPort == Port);

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;
        var type = data[1];
        var sequence = (data[2] << 8) | data[3];
        var textLength = context.Length - HeaderLength;

        var fields = new List<ProtocolField>
        {
            new("myproto.version", data[0].ToString(), context.Offset, 1),
            new("myproto.type", type == 1 ? "request" : type == 2 ? "reply" : "type " + type, context.Offset + 1, 1),
            new("myproto.sequence", sequence.ToString(), context.Offset + 2, 2),
        };

        if (textLength > 0)
        {
            var text = System.Text.Encoding.ASCII.GetString(data.Slice(HeaderLength, textLength));
            fields.Add(new ProtocolField("myproto.text", Printable(text), context.Offset + HeaderLength, textLength));
        }

        var summary = $"MyProto v{data[0]} {(type == 1 ? "request" : type == 2 ? "reply" : "message")} #{sequence}";
        var layer = new ProtocolLayer("myproto", "MyProto", context.Offset, HeaderLength, context.Length, summary, fields);
        return DissectionResult.Final(layer);
    }

    private static string Printable(string text) =>
        new(text.Select(c => c is >= ' ' and < (char)127 ? c : '.').ToArray());
}
