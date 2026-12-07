namespace PackWhisper.Core.Sessions;

public enum BookmarkTarget { Packet, Connection }

/// <summary>
/// A bookmark with an optional note on a packet or a connection (G4).
/// <paramref name="Target"/> is the packet number ("42") or the connection key.
/// </summary>
public sealed record Bookmark(
    Guid Id,
    BookmarkTarget Kind,
    string Target,
    string Note,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Notes are free text typed by the user; keep them reasonably small.</summary>
    public const int MaxNoteLength = 4000;
}

/// <summary>
/// Bookmarks and notes of one session (G4). Lives in memory with the session and travels
/// in the <c>.pwsession</c> file. At most one bookmark per target: bookmarking the same
/// packet twice updates the note.
/// </summary>
public sealed class BookmarkStore
{
    private readonly Dictionary<(BookmarkTarget, string), Bookmark> _items = new();
    private readonly object _gate = new();

    public event Action? Changed;

    public int Count
    {
        get
        {
            lock (_gate) return _items.Count;
        }
    }

    public IReadOnlyList<Bookmark> List()
    {
        lock (_gate) return _items.Values.OrderBy(b => b.CreatedAt).ThenBy(b => b.Target, StringComparer.Ordinal).ToList();
    }

    public Bookmark? Find(BookmarkTarget kind, string target)
    {
        lock (_gate) return _items.GetValueOrDefault((kind, target));
    }

    /// <summary>Adds a bookmark or updates the note of an existing one.</summary>
    public Bookmark Set(BookmarkTarget kind, string target, string? note, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var at = now ?? DateTimeOffset.UtcNow;
        var text = Clean(note);
        Bookmark result;
        lock (_gate)
        {
            result = _items.TryGetValue((kind, target), out var existing)
                ? existing with { Note = text, UpdatedAt = at }
                : new Bookmark(Guid.NewGuid(), kind, target, text, at, at);
            _items[(kind, target)] = result;
        }

        Changed?.Invoke();
        return result;
    }

    public bool Remove(Guid id)
    {
        bool removed;
        lock (_gate)
        {
            var key = _items.FirstOrDefault(p => p.Value.Id == id).Key;
            removed = key.Item2 is not null && _items.Remove(key);
        }

        if (removed) Changed?.Invoke();
        return removed;
    }

    /// <summary>Replaces everything (opening a .pwsession).</summary>
    public void Load(IEnumerable<Bookmark> bookmarks)
    {
        lock (_gate)
        {
            _items.Clear();
            foreach (var b in bookmarks)
            {
                if (string.IsNullOrWhiteSpace(b.Target)) continue;
                _items[(b.Kind, b.Target)] = b with { Note = Clean(b.Note) };
            }
        }

        Changed?.Invoke();
    }

    private static string Clean(string? note)
    {
        var text = (note ?? string.Empty).Trim();
        return text.Length > Bookmark.MaxNoteLength ? text[..Bookmark.MaxNoteLength] : text;
    }
}
