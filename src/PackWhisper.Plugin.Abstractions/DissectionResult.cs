namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// Output of one dissector step.
/// </summary>
/// <param name="Layer">The decoded layer.</param>
/// <param name="NextProtocol">Protocol id of the encapsulated data, or null when the chain should stop.</param>
/// <param name="NextOffset">Absolute offset of the encapsulated data.</param>
/// <param name="NextLength">Number of captured bytes of encapsulated data.</param>
public sealed record DissectionResult(
    ProtocolLayer Layer,
    string? NextProtocol,
    int NextOffset,
    int NextLength)
{
    /// <summary>Result for a malformed/truncated header: the layer is shown and the chain stops.</summary>
    public static DissectionResult Final(ProtocolLayer layer) => new(layer, null, 0, 0);
}
