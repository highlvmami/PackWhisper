namespace PackWhisper.Deployment;

public enum SetupType { Full, Recommended, Custom }

/// <summary>Totals shown live on the component page (section 15, step 4).</summary>
public sealed record SetupTotals(long DownloadBytes, long InstalledBytes, TimeSpan? EstimatedDownload);

/// <summary>Pure rules of the setup wizard: which components a setup type selects and what it costs.</summary>
public static class SetupPlanner
{
    /// <summary>Components selected by a setup type. Required components are always included.</summary>
    public static IReadOnlySet<string> Select(UpdateManifest manifest, SetupType type, IEnumerable<string>? custom = null)
    {
        var ids = type switch
        {
            SetupType.Full => manifest.Components.Select(c => c.Id),
            SetupType.Recommended => manifest.Components.Where(c => c.Required || c.Recommended).Select(c => c.Id),
            _ => (custom ?? []).Concat(manifest.Components.Where(c => c.Required).Select(c => c.Id)),
        };
        return ids.Where(id => manifest.Component(id) is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Required components can never be unselected.</summary>
    public static IReadOnlySet<string> Toggle(UpdateManifest manifest, IReadOnlySet<string> selection, string id, bool selected)
    {
        var next = selection.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var component = manifest.Component(id);
        if (component is null || component.Required) return next;
        if (selected) next.Add(id);
        else next.Remove(id);
        return next;
    }

    /// <param name="alreadyInstalled">Components already present with the same version (repair/modify) need no download.</param>
    public static SetupTotals Totals(UpdateManifest manifest, IReadOnlySet<string> selection, double? measuredBytesPerSecond,
        InstallState? alreadyInstalled = null)
    {
        var chosen = manifest.Components.Where(c => selection.Contains(c.Id)).ToArray();
        var download = chosen
            .Where(c => alreadyInstalled?.Component(c.Id)?.Version != c.Version)
            .Sum(c => c.SizeBytes);
        var installed = chosen.Sum(c => c.InstalledSizeBytes);
        return new SetupTotals(download, installed,
            measuredBytesPerSecond is > 0 ? TransferStats.Estimate(download, measuredBytesPerSecond.Value) : null);
    }

    /// <summary>Step 5: enough free space? Keeps a safety margin for the backup made during updates.</summary>
    public static bool HasEnoughSpace(long freeBytes, SetupTotals totals) =>
        freeBytes >= totals.InstalledBytes + totals.DownloadBytes + 50L * 1024 * 1024;

    /// <summary>The setup wizard replaces itself when the manifest has a newer installer.</summary>
    public static bool InstallerNeedsUpdate(UpdateManifest manifest, SemVersion running) =>
        SemVersion.TryParse(manifest.Installer.Version, out var latest) && latest > running;

    public static string DefaultInstallDirectory(bool allUsers, string productName) => allUsers
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), productName)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", productName);
}

/// <summary>
/// Offline full package (section 15): a folder with <c>manifest.json</c> and the component
/// ZIPs next to the installer. Downloads are then replaced by local copies (still SHA-256 verified).
/// </summary>
public sealed class OfflinePackage
{
    private OfflinePackage(string directory, UpdateManifest manifest)
    {
        Directory = directory;
        Manifest = manifest;
    }

    public string Directory { get; }
    public UpdateManifest Manifest { get; }

    public static OfflinePackage? TryOpen(string directory)
    {
        var path = Path.Combine(directory, ManifestClient.ManifestAssetName);
        if (!File.Exists(path)) return null;
        var manifest = UpdateManifest.Parse(File.ReadAllText(path));
        return manifest.Components.All(c => File.Exists(LocalPath(directory, c))) ? new OfflinePackage(directory, manifest) : null;
    }

    public string LocalFile(IDownloadable item) => LocalPath(Directory, item);

    /// <summary>The file name is the last segment of the download URL (how the release workflow names assets).</summary>
    private static string LocalPath(string directory, IDownloadable item) =>
        Path.Combine(directory, Uri.UnescapeDataString(new Uri(item.Url).Segments[^1]));

    /// <summary>Copies a component from the package while verifying its SHA-256, like a download.</summary>
    public async Task CopyAsync(IDownloadable item, string destination, Action<long>? onBytes, CancellationToken ct)
    {
        await using var source = File.OpenRead(LocalFile(item));
        string actual;
        await using (var target = File.Create(destination))
        {
            actual = await Downloader.CopyAndHashAsync(source, target, onBytes, ct);
        }

        if (!string.Equals(actual, item.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(destination);
            throw new ChecksumMismatchException(item.Url, item.Sha256, actual);
        }
    }
}
