namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// One decoded layer of a packet (one ring of the "packet onion").
/// </summary>
/// <param name="ProtocolId">See <see cref="ProtocolIds"/>.</param>
/// <param name="DisplayName">Short protocol name (not translated: protocol names are universal), e.g. <c>TCP</c>.</param>
/// <param name="Offset">Absolute offset of the layer's header in the frame.</param>
/// <param name="HeaderLength">Length of this layer's own header in bytes.</param>
/// <param name="TotalLength">Header plus everything it encapsulates (as far as captured).</param>
/// <param name="Summary">One-line summary, e.g. <c>52344 → 443 [SYN] Seq=123</c>.</param>
/// <param name="Fields">Header fields in wire order.</param>
public sealed record ProtocolLayer(
    string ProtocolId,
    string DisplayName,
    int Offset,
    int HeaderLength,
    int TotalLength,
    string Summary,
    IReadOnlyList<ProtocolField> Fields);
