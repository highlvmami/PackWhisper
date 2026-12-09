using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Server.Api;

/// <summary>One row of the packet list. Compact on purpose: thousands are sent per second.</summary>
public sealed record PacketRowDto(
    long N,
    double T,
    string Src,
    string Dst,
    string Proto,
    int Len,
    string Info,
    int? SrcPort,
    int? DstPort,
    IReadOnlyList<string>? Flags,
    IReadOnlyList<string>? Notes = null,
    string? Domain = null,
    string? Conn = null)
{
    public static PacketRowDto From(PacketInfo p) => new(
        p.Number,
        p.Timestamp.ToUnixTimeMilliseconds() + p.Timestamp.Ticks % TimeSpan.TicksPerMillisecond / 10_000.0,
        p.Source,
        p.Destination,
        p.Protocol,
        p.Raw.OriginalLength,
        p.Summary,
        p.Facts.SourcePort,
        p.Facts.DestinationPort,
        p.Facts.TcpFlags is { } f ? TcpFlagsFormatter.Names(f) : null,
        p.Analysis.Notes.Count > 0 ? p.Analysis.Notes.ToArray() : null,
        p.Analysis.Domain,
        p.Analysis.ConnectionKey);
}

/// <summary>Full packet for the detail view (layers now; packet onion C2 and hex view C9 build on it).</summary>
public sealed record PacketDetailDto(long N, double T, int CapturedLength, int OriginalLength, string LinkType,
    IReadOnlyList<ProtocolLayer> Layers, string BytesBase64)
{
    public static PacketDetailDto From(PacketInfo p, IReadOnlyList<ProtocolLayer>? layers = null) => new(p.Number, p.Timestamp.ToUnixTimeMilliseconds(),
        p.Raw.CapturedLength, p.Raw.OriginalLength, p.Raw.LinkType.ToString(), layers ?? p.Layers, Convert.ToBase64String(p.Raw.Data));
}

/// <summary>SignalR "packets" message: rows of one session. <see cref="Skipped"/> rows were sampled away (H1).</summary>
public sealed record PacketBatchDto(Guid SessionId, IReadOnlyList<PacketRowDto> Rows, int Skipped = 0);

/// <summary>SignalR "events" message: NetEvents of one session (H1 sampled).</summary>
public sealed record EventBatchDto(Guid SessionId, IReadOnlyList<EventDto> Events, int Skipped = 0);

/// <summary>SignalR "connections" message: connections that changed during the last batch.</summary>
public sealed record ConnectionBatchDto(Guid SessionId, IReadOnlyList<ConnectionDto> Connections);

public sealed record SessionStatusDto(
    Guid? Id,
    string State,
    string? SourceKind,
    string? SourceName,
    long Packets,
    long Bytes,
    double PacketsPerSecond,
    double? Progress,
    long Dropped,
    long ManagedMemoryBytes,
    string? ErrorCode,
    string? ErrorDetail,
    bool Truncated,
    long Events = 0,
    int Connections = 0,
    long BufferBytes = 0,
    long BufferLimitBytes = 0,
    long Evicted = 0,
    long? FirstPacket = null,
    string? CaptureFilter = null,
    int Bookmarks = 0,
    bool ProcessMapping = false)
{
    public static SessionStatusDto Idle(long memory) =>
        new(null, "idle", null, null, 0, 0, 0, null, 0, memory, null, null, false);
}

/// <summary>A bookmark/note (G4) for the UI.</summary>
public sealed record BookmarkDto(Guid Id, string Kind, string Target, string Note, double CreatedAt, double UpdatedAt)
{
    public static BookmarkDto From(Bookmark b) => new(b.Id, b.Kind == BookmarkTarget.Packet ? "packet" : "connection", b.Target,
        b.Note, b.CreatedAt.ToUnixTimeMilliseconds(), b.UpdatedAt.ToUnixTimeMilliseconds());
}

public sealed record SetBookmarkRequest(string Kind, string Target, string? Note);

/// <param name="Ranges">Inclusive packet number ranges [from, to]; null = every packet in memory.</param>
/// <param name="Connection">Only packets of this connection.</param>
public sealed record ExportRequest(string Format, IReadOnlyList<long[]>? Ranges, string? Connection);

/// <summary>M3: same selection as <see cref="ExportRequest"/> plus what to remove.</summary>
public sealed record AnonymizeRequest(IReadOnlyList<long[]>? Ranges, string? Connection, bool RemovePayload = true, bool ScrubDnsNames = true, bool NormalizeTime = true)
{
    public ExportRequest ToExportRequest() => new("pcapng", Ranges, Connection);

    public PackWhisper.Capture.Files.AnonymizeOptions ToOptions() => new(RemovePayload, ScrubDnsNames, NormalizeTime);
}

public sealed record CheckFilterRequest(string? Expression);

public sealed record AppFilterRequest(string Name);

/// <summary>Error body. <see cref="Code"/> is an i18n key the UI translates.</summary>
public sealed record ApiError(string Code, string? Detail = null);

public sealed record StartLiveRequest(string InterfaceId, string? Filter = null);
