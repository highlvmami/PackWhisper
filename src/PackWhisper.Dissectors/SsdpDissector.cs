using System.Text;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Dissectors;

/// <summary>
/// SSDP (UPnP discovery) on UDP port 1900: devices on a local network announce themselves with NOTIFY and
/// computers search with M-SEARCH. The messages look like HTTP headers over UDP.
/// </summary>
public sealed class SsdpDissector : IProtocolDissector
{
    private static readonly string[] Starts = ["M-SEARCH * HTTP/1.1", "NOTIFY * HTTP/1.1", "HTTP/1.1 200 OK"];
    private static readonly string[] Shown = ["ST", "NT", "NTS", "USN", "SERVER", "LOCATION", "MAN", "HOST"];

    public DissectorDescriptor Descriptor { get; } =
        new("builtin.ssdp", "SSDP", BuiltInDissectors.Version, [ProtocolIds.UdpPayload], Priority: 10);

    public bool CanDissect(DissectionContext context)
    {
        if (context.Length < 16 || !(context.Facts.SourcePort == 1900 || context.Facts.DestinationPort == 1900)) return false;
        var head = Encoding.ASCII.GetString(context.Data.Slice(0, Math.Min(context.Length, 24)));
        return Starts.Any(s => head.StartsWith(s, StringComparison.Ordinal));
    }

    public DissectionResult Dissect(DissectionContext context)
    {
        var o = context.Offset;
        var text = Encoding.ASCII.GetString(context.Data.Slice(0, Math.Min(context.Length, 2048)));
        var lines = text.Split("\r\n");
        var first = lines[0];
        var fields = new List<ProtocolField> { new("ssdp.request", first, o, Math.Min(first.Length, context.Length)) };
        string? target = null;
        var pos = first.Length + 2;
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                var name = line[..colon].Trim().ToUpperInvariant();
                var value = line[(colon + 1)..].Trim();
                if (Shown.Contains(name))
                {
                    fields.Add(new($"ssdp.{name.ToLowerInvariant()}", value, o + Math.Min(pos, context.Length - 1), Math.Max(1, Math.Min(line.Length, context.Length - pos))));
                    if (name is "ST" or "NT") target = value;
                }
            }
            pos += line.Length + 2;
        }

        context.Facts.TopProtocol = ProtocolIds.Ssdp;
        var kind = first.StartsWith("M-SEARCH", StringComparison.Ordinal) ? "M-SEARCH" : first.StartsWith("NOTIFY", StringComparison.Ordinal) ? "NOTIFY" : "Response";
        return DissectionResult.Final(new ProtocolLayer(ProtocolIds.Ssdp, "SSDP", o, context.Length, context.Length,
            $"SSDP {kind}" + (target is null ? "" : $" {target}"), fields));
    }
}
