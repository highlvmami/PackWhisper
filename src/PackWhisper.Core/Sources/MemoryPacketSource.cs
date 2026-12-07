using System.Runtime.CompilerServices;
using PackWhisper.Core.Packets;

namespace PackWhisper.Core.Sources;

/// <summary>A finite source over an in-memory list. Used by tests and later by demo scenarios.</summary>
public sealed class MemoryPacketSource : IPacketSource
{
    private readonly IReadOnlyList<RawPacket> _packets;
    private int _position;

    public MemoryPacketSource(IEnumerable<RawPacket> packets, string displayName = "memory")
    {
        _packets = packets.ToArray();
        DisplayName = displayName;
    }

    public PacketSourceKind Kind => PacketSourceKind.Memory;
    public string DisplayName { get; }
    public bool IsLive => false;
    public SourceProgress? Progress => new(_position, _packets.Count);

    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (; _position < _packets.Count; _position++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return _packets[_position];
            await Task.Yield();
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
