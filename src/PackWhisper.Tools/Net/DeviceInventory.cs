using System.Text.Json;

namespace PackWhisper.Tools.Net;

/// <summary>A device the user has seen on their own network. Only what a scan shows plus the name and note the user typed.</summary>
public sealed record InventoryDevice(
    string Mac, string? Name, string? Note, string LastAddress, string? Vendor, string? HostName, string Kind,
    DateTimeOffset FirstSeen, DateTimeOffset LastSeen, int Scans);

/// <summary>
/// Item 4: the devices found by earlier LAN scans, kept in a small JSON file on this computer so a new device can be noticed.
/// It grows only when the user runs a scan (with consent). "Forget all" deletes the file.
/// </summary>
public sealed class DeviceInventory(string path)
{
    private readonly object _gate = new();
    private Dictionary<string, InventoryDevice>? _devices;

    public const int MaxDevices = 1000;

    public static string Normalize(string mac) => mac.Trim().ToLowerInvariant().Replace('-', ':');

    public IReadOnlyList<InventoryDevice> All()
    {
        lock (_gate) return Load().Values.OrderBy(d => d.Name ?? d.HostName ?? d.LastAddress, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Adds what a scan found. Returns the addresses (MACs) that were never seen before.</summary>
    public IReadOnlyList<string> Merge(IEnumerable<LanDevice> found, DateTimeOffset now)
    {
        var fresh = new List<string>();
        lock (_gate)
        {
            var map = Load();
            foreach (var d in found)
            {
                var mac = Normalize(d.Mac);
                if (mac.Length == 0) continue;
                if (map.TryGetValue(mac, out var old))
                    map[mac] = old with { LastAddress = d.Address, Vendor = d.Vendor ?? old.Vendor, HostName = d.HostName ?? old.HostName, Kind = d.Kind, LastSeen = now, Scans = old.Scans + 1 };
                else if (map.Count < MaxDevices)
                {
                    map[mac] = new InventoryDevice(mac, null, null, d.Address, d.Vendor, d.HostName, d.Kind, now, now, 1);
                    fresh.Add(mac);
                }
            }
            Save(map);
        }
        return fresh;
    }

    public bool Describe(string mac, string? name, string? note)
    {
        lock (_gate)
        {
            var map = Load();
            var key = Normalize(mac);
            if (!map.TryGetValue(key, out var d)) return false;
            map[key] = d with { Name = Clean(name, 60), Note = Clean(note, 300) };
            Save(map);
            return true;
        }
    }

    public bool Remove(string mac)
    {
        lock (_gate)
        {
            var map = Load();
            var removed = map.Remove(Normalize(mac));
            if (removed) Save(map);
            return removed;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _devices = new Dictionary<string, InventoryDevice>();
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { /* next save overwrites it */ }
        }
    }

    private static string? Clean(string? text, int max)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length > max ? text.Substring(0, max) : text;
    }

    private Dictionary<string, InventoryDevice> Load()
    {
        if (_devices is not null) return _devices;
        try
        {
            if (File.Exists(path))
                _devices = (JsonSerializer.Deserialize<List<InventoryDevice>>(File.ReadAllText(path)) ?? []).ToDictionary(d => Normalize(d.Mac), d => d);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { /* start empty */ }
        return _devices ??= new Dictionary<string, InventoryDevice>();
    }

    private void Save(Dictionary<string, InventoryDevice> map)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(map.Values.ToList()));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* keep working in memory */ }
    }
}
