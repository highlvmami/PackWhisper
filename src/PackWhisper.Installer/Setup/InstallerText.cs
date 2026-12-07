using System.Globalization;
using System.Reflection;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Localization;

namespace PackWhisper.Installer.Setup;

/// <summary>Installer strings come from the embedded <c>content/i18n</c> files, section "installer" (E5).</summary>
public static class InstallerText
{
    private static readonly LocalizationCatalog Catalog = Load();

    public static string Language { get; set; } =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "tr";

    public static IReadOnlyCollection<string> Languages => Catalog.Languages;

    /// <summary>Translates <c>installer.&lt;key&gt;</c>; <c>{product}</c> is always filled from the single branding source.</summary>
    public static string T(string key, params (string Name, string Value)[] args)
    {
        var map = new Dictionary<string, string> { ["product"] = AppInfo.ProductName };
        foreach (var (name, value) in args) map[name] = value;
        return Catalog.Get(Language, "installer." + key, map);
    }

    public static string? Document(string name)
    {
        using var stream = typeof(InstallerText).Assembly.GetManifestResourceStream("docs." + name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static LocalizationCatalog Load()
    {
        var catalog = new LocalizationCatalog();
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("i18n.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            catalog.Add(name["i18n.".Length..^".json".Length], stream);
        }

        return catalog;
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : value.ToString(value < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    public static string FormatDuration(TimeSpan? span)
    {
        if (span is null) return "—";
        var s = span.Value;
        if (s.TotalHours >= 1) return $"{(int)s.TotalHours}:{s.Minutes:00}:{s.Seconds:00}";
        return $"{s.Minutes:00}:{s.Seconds:00}";
    }
}
