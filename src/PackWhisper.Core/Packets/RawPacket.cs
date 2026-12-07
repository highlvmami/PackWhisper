namespace PackWhisper.Core.Packets;

/// <summary>
/// A captured frame exactly as the source delivered it. Lives only in memory for the
/// duration of a session (H3: payloads are never persisted).
/// </summary>
/// <param name="Timestamp">Capture time (UTC).</param>
/// <param name="LinkType">Link-layer type of <paramref name="Data"/>.</param>
/// <param name="Data">Captured bytes (may be shorter than the frame on the wire, see snaplen).</param>
/// <param name="OriginalLength">Length of the frame on the wire.</param>
/// <param name="InterfaceId">Source interface (live capture / pcapng), if known.</param>
public sealed record RawPacket(
    DateTimeOffset Timestamp,
    LinkType LinkType,
    byte[] Data,
    int OriginalLength,
    string? InterfaceId = null)
{
    public int CapturedLength => Data.Length;

    /// <summary>Packet comment from a pcapng file (Wireshark "packet comment"); becomes a G4 note.</summary>
    public string? Comment { get; init; }
}
