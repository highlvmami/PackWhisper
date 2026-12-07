namespace PackWhisper.Plugin.Abstractions;

/// <summary>Metadata shown in the plugin list (settings) and used for ordering.</summary>
/// <param name="Id">Unique id, e.g. <c>builtin.tcp</c>.</param>
/// <param name="Name">Display name.</param>
/// <param name="Version">Semantic version of the dissector.</param>
/// <param name="Protocols">Protocol ids this dissector claims (see <see cref="ProtocolIds"/>).</param>
/// <param name="Priority">Higher wins when two dissectors claim the same data.</param>
public sealed record DissectorDescriptor(
    string Id,
    string Name,
    string Version,
    IReadOnlyList<string> Protocols,
    int Priority = 0);

/// <summary>
/// A protocol dissector (O1). Built-in dissectors implement this interface too, so the
/// built-in ones are just plugins that ship with the app.
///
/// Implementations must be stateless and thread-safe: the same instance may decode
/// packets from several threads. Per-connection state (TCP streams, DNS id matching)
/// belongs to Core's connection tracking, not to dissectors.
/// </summary>
public interface IProtocolDissector
{
    DissectorDescriptor Descriptor { get; }

    /// <summary>
    /// Quick check whether this dissector understands the data. Usually
    /// <c>Descriptor.Protocols.Contains(context.ProtocolHint)</c>, but heuristic
    /// dissectors (e.g. QUIC on UDP/443) may look at the bytes.
    /// </summary>
    bool CanDissect(DissectionContext context);

    /// <summary>Decodes the header, fills <see cref="DissectionContext.Facts"/> and returns the layer.</summary>
    DissectionResult Dissect(DissectionContext context);
}
