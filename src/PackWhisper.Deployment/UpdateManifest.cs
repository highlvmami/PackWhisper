using System.Text.Json;
using System.Text.Json.Serialization;

namespace PackWhisper.Deployment;

/// <summary>
/// <c>manifest.json</c> attached to every GitHub release (section 14). Produced by
/// <c>scripts/release/make_manifest.py</c> in the release workflow.
/// </summary>
public sealed record UpdateManifest
{
    public required AppReleaseInfo App { get; init; }
    public required InstallerReleaseInfo Installer { get; init; }
    public required IReadOnlyList<ComponentRelease> Components { get; init; }
    public NpcapRequirement? Npcap { get; init; }

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static UpdateManifest Parse(string json)
    {
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions)
            ?? throw new InvalidDataException("Empty manifest.");
        manifest.Validate();
        return manifest;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Rejects manifests that would make the updater do something unsafe.</summary>
    public void Validate()
    {
        if (!SemVersion.TryParse(App.Version, out _)) throw new InvalidDataException("app.version is invalid.");
        if (App.MinSupportedVersion is not null && !SemVersion.TryParse(App.MinSupportedVersion, out _))
            throw new InvalidDataException("app.minSupportedVersion is invalid.");
        if (Components.Count == 0 || !Components.Any(c => c.Required))
            throw new InvalidDataException("At least one required component is needed.");
        foreach (var c in Components.Append<IDownloadable>(Installer))
        {
            if (!Uri.TryCreate(c.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException($"Download URL must be https: {c.Url}");
            if (c.Sha256.Length != 64 || !c.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException($"Invalid SHA-256 for {c.Url}");
        }

        if (Components.Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Components.Count)
            throw new InvalidDataException("Duplicate component ids.");
        if (Components.Any(c => !ComponentIds.IsValid(c.Id)))
            throw new InvalidDataException("Component ids may only contain a-z, 0-9 and '-'.");
    }

    public ComponentRelease? Component(string id) =>
        Components.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Text in Turkish and English (E5).</summary>
public sealed record LocalizedText(string Tr, string En)
{
    public string For(string language) => language == "en" ? (string.IsNullOrEmpty(En) ? Tr : En) : (string.IsNullOrEmpty(Tr) ? En : Tr);
}

public sealed record AppReleaseInfo
{
    public required string Version { get; init; }
    public string? MinSupportedVersion { get; init; }
    public DateTimeOffset? ReleaseDate { get; init; }
    public LocalizedText? Changelog { get; init; }
    public string? ReleaseNotesUrl { get; init; }
}

public interface IDownloadable
{
    string Url { get; }
    long SizeBytes { get; }
    string Sha256 { get; }
}

public sealed record InstallerReleaseInfo : IDownloadable
{
    public required string Version { get; init; }
    public required string Url { get; init; }
    public long SizeBytes { get; init; }
    public required string Sha256 { get; init; }
}

public sealed record ComponentRelease : IDownloadable
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public LocalizedText? Description { get; init; }
    public bool Required { get; init; }
    /// <summary>Selected in the "Recommended" setup type.</summary>
    public bool Recommended { get; init; }
    public required string Version { get; init; }
    public required string Url { get; init; }
    public long SizeBytes { get; init; }
    public long InstalledSizeBytes { get; init; }
    public required string Sha256 { get; init; }
    /// <summary>
    /// Hash over the component's file contents. The release script keeps the previous version
    /// number when it is unchanged, so updates download only components that really changed.
    /// </summary>
    public string? ContentHash { get; init; }
}

public sealed record NpcapRequirement(string MinVersion, string DownloadPage);

public static class ComponentIds
{
    public const string Core = "core";
    public const string Runtime = "runtime";
    public const string Lessons = "lessons";
    public const string Demo = "demo";
    public const string Ctf = "ctf";
    public const string GeoIp = "geoip";
    public const string Cli = "cli";
    public const string PluginSample = "plugin-sample";

    public static bool IsValid(string id) =>
        id.Length is > 0 and <= 40 && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
