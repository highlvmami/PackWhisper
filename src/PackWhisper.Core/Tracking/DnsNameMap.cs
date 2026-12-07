using System.Net;

namespace PackWhisper.Core.Tracking;

/// <summary>
/// IP → domain name learned from DNS answers (B2). When the browser asks for
/// "www.example.com" and gets 93.184.216.34, later connections to that address are shown
/// as "www.example.com" instead of a bare IP. The name the application asked for is kept
/// (not the CNAME target), because that is the site the user recognises.
/// </summary>
public sealed class DnsNameMap
{
    private readonly Dictionary<IPAddress, Entry> _names = new();
    private readonly object _gate = new();

    public sealed record Entry(string Name, DateTimeOffset LearnedAt, TimeSpan Ttl, string Source);

    public void Learn(IPAddress address, string name, DateTimeOffset at, TimeSpan ttl, string source = "dns")
    {
        if (string.IsNullOrEmpty(name)) return;
        lock (_gate)
        {
            // A real DNS answer always wins over a name guessed from TLS SNI.
            if (source != "dns" && _names.TryGetValue(address, out var existing) && existing.Source == "dns") return;
            _names[address] = new Entry(name.TrimEnd('.'), at, ttl, source);
        }
    }

    /// <summary>Latest name for <paramref name="address"/>. Expired TTLs are still returned: a capture file is history.</summary>
    public string? Lookup(IPAddress address)
    {
        lock (_gate)
        {
            return _names.TryGetValue(address, out var entry) ? entry.Name : null;
        }
    }

    public IReadOnlyDictionary<IPAddress, Entry> Snapshot()
    {
        lock (_gate)
        {
            return new Dictionary<IPAddress, Entry>(_names);
        }
    }

    public int Count
    {
        get
        {
            lock (_gate) return _names.Count;
        }
    }
}
