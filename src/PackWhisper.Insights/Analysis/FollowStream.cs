using PackWhisper.Core.Packets;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <param name="Data">The new bytes of this direction. Only sent to the screen, never stored (H3).</param>
public sealed record StreamChunk(bool FromClient, byte[] Data, long Packet, double Time);

public sealed record FollowedStream(string Connection, IReadOnlyList<StreamChunk> Chunks, long ClientBytes, long ServerBytes, bool Truncated, int Retransmitted, bool Decrypted = false);

/// <summary>
/// P6 — "Follow stream": the payload of one connection in order, client and server in different colours.
/// TCP segments are put in sequence order and retransmitted bytes are skipped; UDP datagrams are shown as they came.
/// </summary>
public static class FollowStream
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public static FollowedStream? Build(AnalysisInput input, string connectionKey) => Build(input, connectionKey, MaxBytes);

    public static FollowedStream? Build(AnalysisInput input, string connectionKey, int maxBytes)
    {
        var connection = input.Connections.FirstOrDefault(c => c.Key == connectionKey);
        if (connection is null) return null;

        var chunks = new List<StreamChunk>();
        long clientBytes = 0, serverBytes = 0;
        var retransmitted = 0;
        var truncated = false;
        var tcp = connection.Transport == "tcp";
        // Next expected raw sequence number per direction.
        var next = new uint?[2];

        foreach (var p in input.Packets)
        {
            if (p.Analysis.ConnectionKey != connectionKey) continue;
            var layer = p.Layers.FirstOrDefault(l => l.ProtocolId == (tcp ? ProtocolIds.Tcp : ProtocolIds.Udp));
            if (layer is null) continue;
            var start = layer.Offset + layer.HeaderLength;
            var end = Math.Min(p.Raw.Data.Length, layer.Offset + layer.TotalLength);
            if (end <= start) continue;
            var fromClient = p.Facts.SourcePort == connection.Client.Port && p.Facts.SourceAddress?.Equals(connection.Client.Address) == true;
            var payload = p.Raw.Data.AsSpan(start, end - start);

            if (tcp && p.Facts.TcpSequenceNumber is { } seq)
            {
                var d = fromClient ? 0 : 1;
                if (next[d] is { } expected)
                {
                    var overlap = unchecked((int)(expected - seq));   // > 0: part or all of this segment was already seen
                    if (overlap >= payload.Length) { retransmitted++; continue; }
                    if (overlap > 0) { payload = payload[overlap..]; retransmitted++; }
                }
                var after = unchecked(seq + (uint)(end - start));
                if (next[d] is not { } cur || unchecked((int)(after - cur)) > 0) next[d] = after;
            }

            if (clientBytes + serverBytes + payload.Length > maxBytes)
            {
                payload = payload[..Math.Max(0, maxBytes - (int)(clientBytes + serverBytes))];
                truncated = true;
            }
            if (payload.Length == 0) break;
            if (fromClient) clientBytes += payload.Length; else serverBytes += payload.Length;

            // Neighbouring pieces of the same direction become one block of text.
            if (chunks.Count > 0 && chunks[^1].FromClient == fromClient)
                chunks[^1] = chunks[^1] with { Data = [.. chunks[^1].Data, .. payload] };
            else
                chunks.Add(new StreamChunk(fromClient, payload.ToArray(), p.Number, p.Timestamp.ToUnixTimeMilliseconds()));
            if (truncated) break;
        }
        return new FollowedStream(connectionKey, chunks, clientBytes, serverBytes, truncated, retransmitted);
    }
}
