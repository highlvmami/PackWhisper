using System.Text.Json;

namespace PackWhisper.Core.Localization;

/// <summary>
/// i18n strings (E5). Source files are <c>content/i18n/&lt;lang&gt;.json</c>, nested JSON objects
/// flattened to dotted keys (<c>{"capture":{"start":"Başlat"}}</c> → <c>capture.start</c>).
/// The web UI bundles the same files, so there is a single source for every visible text.
/// Missing keys fall back to the fallback language, then to the key itself.
/// </summary>
public sealed class LocalizationCatalog
{
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _languages = new(StringComparer.OrdinalIgnoreCase);

    public LocalizationCatalog(string fallbackLanguage = "tr") => FallbackLanguage = fallbackLanguage;

    public string FallbackLanguage { get; }

    public IReadOnlyCollection<string> Languages => _languages.Keys;

    public static LocalizationCatalog LoadDirectory(string directory, string fallbackLanguage = "tr")
    {
        var catalog = new LocalizationCatalog(fallbackLanguage);
        if (!Directory.Exists(directory)) return catalog;
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            using var stream = File.OpenRead(file);
            catalog.Add(Path.GetFileNameWithoutExtension(file), stream);
        }

        return catalog;
    }

    public void Add(string language, Stream json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var flat = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(document.RootElement, prefix: null, flat);
        _languages[language] = flat;
    }

    /// <summary>Translates <paramref name="key"/>; <c>{name}</c> placeholders are replaced from <paramref name="args"/>.</summary>
    public string Get(string language, string key, IReadOnlyDictionary<string, string>? args = null)
    {
        var text = Lookup(language, key) ?? Lookup(FallbackLanguage, key) ?? key;
        if (args is null) return text;
        foreach (var (name, value) in args)
        {
            text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        }

        return text;
    }

    public IReadOnlyDictionary<string, string> GetAll(string language) =>
        _languages.TryGetValue(language, out var map) ? map : new Dictionary<string, string>();

    private string? Lookup(string language, string key) =>
        _languages.TryGetValue(language, out var map) && map.TryGetValue(key, out var value) ? value : null;

    private static void Flatten(JsonElement element, string? prefix, Dictionary<string, string> target)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Flatten(property.Value, prefix is null ? property.Name : $"{prefix}.{property.Name}", target);
                }
                break;
            case JsonValueKind.String:
                if (prefix is not null) target[prefix] = element.GetString()!;
                break;
            default:
                if (prefix is not null) target[prefix] = element.GetRawText();
                break;
        }
    }
}
