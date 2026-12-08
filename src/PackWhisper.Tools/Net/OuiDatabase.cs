namespace PackWhisper.Tools.Net;

/// <summary>MAC prefix to vendor lookup over content/oui/oui.tsv (built by scripts/oui/build_oui.py). Longest prefix wins (36, 28, then 24 bit blocks).</summary>
public sealed class OuiDatabase
{
    public const string Attribution = "MAC vendor data: IEEE Registration Authority OUI registry via oui-data (BSD-2-Clause)";
    private readonly Dictionary<string, string> _map;

    private OuiDatabase(Dictionary<string, string> map) => _map = map;
    public int Count => _map.Count;

    public static OuiDatabase Parse(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var tab = line.IndexOf('\t');
            if (tab is < 6 or > 9) continue;
            map[line[..tab].ToUpperInvariant()] = line[(tab + 1)..].Trim();
        }
        return new OuiDatabase(map);
    }

    public static OuiDatabase? TryLoadFromContent(string contentRoot)
    {
        var path = Path.Combine(contentRoot, "content", "oui", "oui.tsv");
        return File.Exists(path) ? Parse(File.ReadLines(path)) : null;
    }

    /// <summary>Accepts aa:bb:cc:dd:ee:ff, aa-bb-..., aabb.ccdd.eeff or plain hex.</summary>
    public static string? NormalizeMac(string mac)
    {
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        return hex.Length == 12 ? hex : null;
    }

    public string? Lookup(string mac)
    {
        var hex = NormalizeMac(mac);
        if (hex == null) return null;
        foreach (var len in new[] { 9, 7, 6 })
            if (_map.TryGetValue(hex[..len], out var vendor)) return vendor;
        return null;
    }

    /// <summary>A locally administered address: phones use these on purpose for privacy, so no vendor can be known.</summary>
    public static bool IsRandomized(string mac) =>
        NormalizeMac(mac) is { } hex && (Convert.ToInt32(hex[..2], 16) & 0x02) != 0;
}
