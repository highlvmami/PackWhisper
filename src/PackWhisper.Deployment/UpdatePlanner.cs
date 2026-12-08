namespace PackWhisper.Deployment;

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    bool Mandatory,
    SemVersion Current,
    SemVersion? Latest,
    LocalizedText? Changelog,
    IReadOnlyList<ComponentRelease> ComponentsToDownload,
    bool SkippedByUser)
{
    public long DownloadBytes => ComponentsToDownload.Sum(c => c.SizeBytes);

    public static UpdateCheckResult None(SemVersion current) => new(false, false, current, null, null, [], false);
}

/// <summary>
/// Decides whether an update is available and which components must be downloaded
/// (only installed components whose version changed — "değişen bileşenler indirilir").
/// </summary>
public static class UpdatePlanner
{
    public static UpdateCheckResult Plan(UpdateManifest manifest, SemVersion current, InstallState? installed, string? skippedVersion)
    {
        var latest = SemVersion.Parse(manifest.App.Version);
        if (latest <= current) return UpdateCheckResult.None(current);

        var mandatory = manifest.App.MinSupportedVersion is { } min && current < SemVersion.Parse(min);
        var toDownload = manifest.Components
            .Where(c => NeedsDownload(c, installed))
            .ToArray();

        var skipped = !mandatory && skippedVersion is not null &&
                      SemVersion.TryParse(skippedVersion, out var s) && s.Equals(latest);

        return new UpdateCheckResult(!skipped, mandatory, current, latest, manifest.App.Changelog, toDownload, skipped);
    }

    private static bool NeedsDownload(ComponentRelease component, InstallState? installed)
    {
        // Without install.json (development build) only the required components are considered installed.
        var local = installed?.Component(component.Id);
        // A required component the install does not have yet (for example one split out of core later) must come along.
        if (local is null) return component.Required;
        return !SemVersion.TryParse(local.Version, out var lv) || !SemVersion.TryParse(component.Version, out var rv) || !lv.Equals(rv);
    }
}
