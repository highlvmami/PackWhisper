namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// One field of a protocol header, e.g. "TCP / Flags". Used by the packet onion (C2)
/// and the hex view (C9): <see cref="Offset"/> and <see cref="Length"/> are absolute
/// byte positions inside the captured frame so the UI can highlight the bytes.
/// </summary>
/// <param name="Key">Stable key, e.g. <c>tcp.flags</c>. Also the i18n key prefix (<c>field.tcp.flags</c>).</param>
/// <param name="Value">Human readable value, e.g. <c>0x012 (SYN, ACK)</c>.</param>
/// <param name="Offset">Absolute byte offset inside the frame.</param>
/// <param name="Length">Length in bytes (at least 1 for bit fields: the containing bytes).</param>
/// <param name="BitMask">For bit fields: mask applied to the containing bytes. Null for whole-byte fields.</param>
public sealed record ProtocolField(
    string Key,
    string Value,
    int Offset,
    int Length,
    ulong? BitMask = null,
    IReadOnlyList<ProtocolField>? Children = null);
