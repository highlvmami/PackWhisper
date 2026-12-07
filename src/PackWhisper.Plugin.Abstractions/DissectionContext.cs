namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// Input handed to a dissector: the whole captured frame plus where the bytes that
/// belong to it start. Dissectors must never read outside
/// <c>[Offset, Offset + Length)</c> and must tolerate truncated data (snaplen).
/// </summary>
public sealed class DissectionContext
{
    public DissectionContext(ReadOnlyMemory<byte> frame, int offset, int length, string protocolHint,
        IReadOnlyList<ProtocolLayer> previousLayers, PacketFacts facts)
    {
        Frame = frame;
        Offset = offset;
        Length = length;
        ProtocolHint = protocolHint;
        PreviousLayers = previousLayers;
        Facts = facts;
    }

    /// <summary>Complete captured frame.</summary>
    public ReadOnlyMemory<byte> Frame { get; }

    /// <summary>Absolute offset where this dissector's data starts.</summary>
    public int Offset { get; }

    /// <summary>Number of bytes available for this dissector (captured, may be truncated).</summary>
    public int Length { get; }

    /// <summary>Protocol id announced by the previous layer (see <see cref="ProtocolIds"/>).</summary>
    public string ProtocolHint { get; }

    public IReadOnlyList<ProtocolLayer> PreviousLayers { get; }

    /// <summary>Shared typed facts; dissectors read what lower layers wrote and add their own.</summary>
    public PacketFacts Facts { get; }

    /// <summary>The bytes this dissector may read.</summary>
    public ReadOnlySpan<byte> Data => Frame.Span.Slice(Offset, Length);
}
