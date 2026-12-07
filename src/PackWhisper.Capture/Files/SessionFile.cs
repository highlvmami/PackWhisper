using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;

namespace PackWhisper.Capture.Files;

/// <summary>What a <c>.pwsession</c> file says about the session, next to its packets.</summary>
public sealed record SessionFileInfo
{
    public string Format { get; init; } = SessionFile.FormatName;
    public int Version { get; init; } = SessionFile.CurrentVersion;
    public string? AppVersion { get; init; }
    public DateTimeOffset SavedAt { get; init; }
    public string? SourceName { get; init; }
    public string? SourceKind { get; init; }
    public string? CaptureFilter { get; init; }
    public int PacketCount { get; init; }
    /// <summary>Packets the ring buffer had already dropped before saving (A6).</summary>
    public long DroppedBeforeSave { get; init; }
    /// <summary>Packet bookmarks use the packet's position in this file (1 = first packet).</summary>
    public IReadOnlyList<Bookmark> Bookmarks { get; init; } = [];
}

/// <summary>A session file that was read: its info and the packets as an in-memory pcapng stream.</summary>
public sealed record LoadedSession(SessionFileInfo Info, MemoryStream Capture);

/// <summary>
/// <c>.pwsession</c> (G4): a ZIP with <c>session.json</c> (bookmarks, notes, where the
/// capture came from) and <c>capture.pcapng</c> (the packets, notes also written as
/// pcapng packet comments so Wireshark shows them: P11).
///
/// Privacy: like pcap export (A3), the file contains full packet contents; the UI shows the
/// same warning before saving. Reading happens entirely in memory, nothing is unpacked to disk.
/// </summary>
public static class SessionFile
{
    public const string FormatName = "pwsession";
    public const int CurrentVersion = 1;
    public const string InfoEntry = "session.json";
    public const string CaptureEntry = "capture.pcapng";
    public const string Invalid = "errors.session.invalidFile";
    public const string TooNew = "errors.session.tooNew";

    /// <summary>Uncompressed capture size we accept (protects against ZIP bombs).</summary>
    public const long MaxCaptureBytes = 1_900_000_000; // kept in one MemoryStream

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>True when the first bytes look like a ZIP (a .pwsession), not a pcap/pcapng.</summary>
    public static bool LooksLikeSessionFile(ReadOnlySpan<byte> head) =>
        head.Length >= 4 && head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04;

    /// <param name="packets">Packets currently held, oldest first.</param>
    public static void Write(Stream output, IReadOnlyList<PacketInfo> packets, IReadOnlyList<Bookmark> bookmarks,
        string? sourceName, string? sourceKind, string? captureFilter, long droppedBeforeSave, DateTimeOffset? now = null)
    {
        var first = packets.Count > 0 ? packets[0].Number : 1;
        var last = packets.Count > 0 ? packets[^1].Number : 0;

        // Packet bookmarks are renumbered to their position in the file; ones on dropped packets are left out.
        var saved = new List<Bookmark>();
        var notes = new Dictionary<long, string>();
        foreach (var b in bookmarks)
        {
            if (b.Kind == BookmarkTarget.Connection)
            {
                saved.Add(b);
                continue;
            }

            if (!long.TryParse(b.Target, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < first || n > last) continue;
            var position = n - first + 1;
            saved.Add(b with { Target = position.ToString(CultureInfo.InvariantCulture) });
            if (b.Note.Length > 0) notes[n] = b.Note;
        }

        var info = new SessionFileInfo
        {
            AppVersion = AppInfo.Version.ToString(3),
            SavedAt = now ?? DateTimeOffset.UtcNow,
            SourceName = sourceName,
            SourceKind = sourceKind,
            CaptureFilter = captureFilter,
            PacketCount = packets.Count,
            DroppedBeforeSave = droppedBeforeSave,
            Bookmarks = saved,
        };

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        using (var entry = zip.CreateEntry(InfoEntry, CompressionLevel.Optimal).Open())
        {
            JsonSerializer.Serialize(entry, info, Json);
        }

        using (var entry = zip.CreateEntry(CaptureEntry, CompressionLevel.Fastest).Open())
        {
            var items = packets.Select(p => new ExportItem(p.Raw, notes.GetValueOrDefault(p.Number))).ToArray();
            CaptureExporter.Write(entry, items, ExportFormat.PcapNg, sourceName);
        }
    }

    /// <summary>Reads a session file completely into memory.</summary>
    /// <exception cref="CaptureFileException">Not a valid session file, or written by a newer version.</exception>
    public static async Task<LoadedSession> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        // ZipArchive needs a seekable stream; uploads are not.
        var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        buffer.Position = 0;

        try
        {
            using var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: false);
            var infoEntry = zip.GetEntry(InfoEntry) ?? throw new CaptureFileException(Invalid, "session.json missing.");
            var captureEntry = zip.GetEntry(CaptureEntry) ?? throw new CaptureFileException(Invalid, "capture.pcapng missing.");
            if (captureEntry.Length > MaxCaptureBytes) throw new CaptureFileException(Invalid, "Capture too large.");

            SessionFileInfo info;
            await using (var s = infoEntry.Open())
            {
                info = await JsonSerializer.DeserializeAsync<SessionFileInfo>(s, Json, cancellationToken).ConfigureAwait(false)
                       ?? throw new CaptureFileException(Invalid, "Empty session.json.");
            }

            if (info.Format != FormatName) throw new CaptureFileException(Invalid, "Not a PackWhisper session.");
            if (info.Version > CurrentVersion) throw new CaptureFileException(TooNew, $"Session file version {info.Version}.");

            var capture = new MemoryStream((int)Math.Min(captureEntry.Length, int.MaxValue));
            await using (var s = captureEntry.Open())
            {
                await s.CopyToAsync(capture, cancellationToken).ConfigureAwait(false);
            }

            capture.Position = 0;
            return new LoadedSession(info, capture);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw new CaptureFileException(Invalid, ex.Message);
        }
    }
}
