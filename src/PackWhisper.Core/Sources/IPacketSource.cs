using PackWhisper.Core.Packets;

namespace PackWhisper.Core.Sources;

public enum PacketSourceKind { Live, File, Demo, Memory }

/// <summary>
/// Anything that produces packets: live capture (A1), a pcap/pcapng file (A2), demo
/// mode (I1) or a test. Core never knows where packets come from — it only sees this
/// interface, which is what makes the whole pipeline testable without a network card.
/// </summary>
public interface IPacketSource : IAsyncDisposable
{
    PacketSourceKind Kind { get; }

    /// <summary>Human readable name, e.g. the interface name or the file name.</summary>
    string DisplayName { get; }

    /// <summary>
    /// Live sources produce packets in real time; when the session is paused their packets
    /// are dropped. Offline sources are simply not read while paused.
    /// </summary>
    bool IsLive { get; }

    /// <summary>Progress for finite sources (bytes read / total). Null for live sources.</summary>
    SourceProgress? Progress { get; }

    /// <summary>
    /// Yields packets until the source ends (end of file) or <paramref name="cancellationToken"/>
    /// is cancelled (stop). May be enumerated only once.
    /// </summary>
    IAsyncEnumerable<RawPacket> ReadAsync(CancellationToken cancellationToken);
}

/// <param name="BytesRead">Bytes consumed so far.</param>
/// <param name="TotalBytes">Total size, null when unknown.</param>
public readonly record struct SourceProgress(long BytesRead, long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0 ? Math.Clamp((double)BytesRead / TotalBytes.Value, 0, 1) : null;
}
