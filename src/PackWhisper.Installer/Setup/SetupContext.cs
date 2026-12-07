using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using PackWhisper.Core.Branding;
using PackWhisper.Deployment;
using PackWhisper.Installer.Windows;

namespace PackWhisper.Installer.Setup;

/// <summary>What the wizard knows about the release, the machine and an existing installation.</summary>
public sealed class SetupContext
{
    public const string OptionsFile = "setup-options.json";

    public required WizardState State { get; init; }
    public SetupLog Log { get; } = new();
    public UpdateManifest? Manifest { get; private set; }
    public OfflinePackage? Offline { get; private set; }
    public WindowsIntegration.ExistingInstall? Existing { get; private set; }
    public InstallState? ExistingState { get; private set; }
    public double? MeasuredBytesPerSecond { get; private set; }
    public string? ManifestError { get; private set; }

    public static SemVersion RunningVersion => SemVersion.FromVersion(AppInfo.Version);

    public static string ReleasesPage => $"https://github.com/{AppInfo.UpdateRepository}/releases/latest";

    public void DetectExisting()
    {
        Existing = WindowsIntegration.FindExisting();
        ExistingState = Existing is null ? null : InstallState.TryLoad(Existing.Directory);
        Log.Write(Existing is null ? "No existing installation." : $"Existing installation: {Existing.Directory} {Existing.Version}");
    }

    /// <summary>
    /// The offline full package is the folder setup runs from (or <c>--offline</c>). Without one,
    /// the manifest is read from the latest GitHub release.
    /// </summary>
    public async Task LoadManifestAsync(CancellationToken ct)
    {
        ManifestError = null;
        var offlineDir = State.OfflineDirectory ?? Path.GetDirectoryName(Environment.ProcessPath);
        try
        {
            if (offlineDir is not null && OfflinePackage.TryOpen(offlineDir) is { } package)
            {
                Offline = package;
                Manifest = package.Manifest;
                State.OfflineDirectory = offlineDir;
                Log.Write("Offline package: " + offlineDir);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            Log.Write("Offline package unreadable: " + ex.Message);
        }

        try
        {
            using var http = ManifestClient.CreateHttpClient(TimeSpan.FromSeconds(15));
            Manifest = await new ManifestClient(http, AppInfo.UpdateRepository).GetAsync(PackWhisper.Core.Settings.UpdateChannel.Stable, ct);
            Log.Write($"Manifest: app {Manifest.App.Version}, installer {Manifest.Installer.Version}");
            await MeasureSpeedAsync(http, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or JsonException)
        {
            ManifestError = ex.Message;
            Log.Write("Manifest not available: " + ex.Message);
        }
    }

    /// <summary>Downloads the first 512 KB of the largest component to estimate the download time (step 4).</summary>
    private async Task MeasureSpeedAsync(HttpClient http, CancellationToken ct)
    {
        var sample = Manifest?.Components.OrderByDescending(c => c.SizeBytes).FirstOrDefault();
        if (sample is null) return;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, sample.Url);
            request.Headers.Range = new RangeHeaderValue(0, 512 * 1024 - 1);
            var clock = Stopwatch.StartNew();
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while (total < 512 * 1024 && (read = await stream.ReadAsync(buffer, ct)) > 0) total += read;
            if (clock.Elapsed.TotalSeconds > 0 && total > 0) MeasuredBytesPerSecond = total / clock.Elapsed.TotalSeconds;
            Log.Write($"Measured download speed: {MeasuredBytesPerSecond:0} B/s");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Write("Speed measurement failed: " + ex.Message);
        }
    }

    public bool InstallerUpdateAvailable =>
        Manifest is not null && Offline is null && SetupPlanner.InstallerNeedsUpdate(Manifest, RunningVersion);

    /// <summary>Downloads the newer setup program, verifies it and starts it with the same arguments.</summary>
    public async Task<bool> SelfUpdateAsync(string[] args, CancellationToken ct)
    {
        if (Manifest is null) return false;
        var target = Path.Combine(Path.GetTempPath(), $"PackWhisper-Setup-{Manifest.Installer.Version}.exe");
        using var http = ManifestClient.CreateHttpClient(TimeSpan.FromMinutes(10));
        await new Downloader(http).DownloadAsync(Manifest.Installer, target, null, ct);
        Log.Write("Self-update downloaded: " + target);
        var start = new ProcessStartInfo(target) { UseShellExecute = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        Process.Start(start);
        return true;
    }

    /// <summary>Restores the options chosen at install time for update / repair.</summary>
    public void LoadSavedOptions()
    {
        if (Existing is null) return;
        var path = Path.Combine(Existing.Directory, OptionsFile);
        State.InstallDirectory = Existing.Directory;
        State.AllUsers = Existing.AllUsers;
        State.Selection = ExistingState?.Components.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? State.Selection;
        try
        {
            if (!File.Exists(path)) return;
            var saved = JsonSerializer.Deserialize<WizardState>(File.ReadAllText(path), UpdateManifest.JsonOptions);
            if (saved is null) return;
            State.DesktopShortcut = saved.DesktopShortcut;
            State.StartMenuShortcut = saved.StartMenuShortcut;
            State.FileAssociations = saved.FileAssociations;
            State.AddToPath = saved.AddToPath;
            State.AutoUpdateCheck = saved.AutoUpdateCheck;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            Log.Write("Saved options unreadable: " + ex.Message);
        }
    }

    public void SaveOptions()
    {
        try
        {
            File.WriteAllText(Path.Combine(State.InstallDirectory, OptionsFile), JsonSerializer.Serialize(State, UpdateManifest.JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Could not save options: " + ex.Message);
        }
    }

    /// <summary>True when the current process can create files in <paramref name="directory"/> (or its nearest existing parent).</summary>
    public static bool CanWrite(string directory)
    {
        var probe = directory;
        while (!Directory.Exists(probe))
        {
            probe = Path.GetDirectoryName(probe);
            if (probe is null) return false;
        }

        try
        {
            var file = Path.Combine(probe, $".pw-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(file, "");
            File.Delete(file);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>Starts this setup again, optionally elevated (UAC). False when the user declined the prompt.</summary>
    public static bool Relaunch(IEnumerable<string> args, bool elevate, string? executable = null)
    {
        var start = new ProcessStartInfo(executable ?? Environment.ProcessPath!) { UseShellExecute = true };
        if (elevate) start.Verb = "runas";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        try
        {
            Process.Start(start);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // UAC prompt cancelled
        }
    }
}
