using System.Diagnostics;
using PackWhisper.Core.Branding;
using PackWhisper.Deployment;
using PackWhisper.Installer.Windows;

namespace PackWhisper.Installer.Setup;

public enum OutcomeKind { Succeeded, Cancelled, Failed }

public sealed record InstallOutcome(OutcomeKind Kind, TimeSpan Elapsed, long InstalledBytes, string? Error);

/// <summary>Per-component row on the progress page.</summary>
public sealed record ComponentProgress(string Id, double Fraction, string Status);

/// <summary>
/// Runs the install / update / repair / modify (section 15, step 9): download or copy each
/// component (SHA-256 verified), install them as one transaction with <see cref="PackageInstaller"/>,
/// then register with Windows. Cancel or failure at any point rolls everything back.
/// </summary>
public sealed class InstallEngine(UpdateManifest manifest, OfflinePackage? offline, SetupLog log)
{
    public event Action<TransferProgress>? Overall;
    public event Action<ComponentProgress>? Component;
    public event Action<string>? Operation;

    /// <summary>Which components get files and which get removed, for the chosen mode.</summary>
    public static (IReadOnlyList<ComponentRelease> Install, IReadOnlyList<string> Remove) Plan(
        UpdateManifest manifest, WizardState state, InstallState? existing)
    {
        var force = state.Mode == WizardMode.Repair;
        var install = manifest.Components
            .Where(c => state.Selection.Contains(c.Id))
            .Where(c => force || existing?.Component(c.Id)?.Version != c.Version)
            .ToList();
        var remove = existing?.Components.Select(c => c.Id).Where(id => !state.Selection.Contains(id)).ToList() ?? [];
        return (install, remove);
    }

    public async Task<InstallOutcome> RunAsync(WizardState state, InstallState? existing, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var (install, remove) = Plan(manifest, state, existing);
        var staging = Path.Combine(Path.GetTempPath(), "PackWhisper-setup-" + Guid.NewGuid().ToString("N")[..8]);
        var integrated = false;
        log.Write($"{state.Mode}: {state.InstallDirectory} allUsers={state.AllUsers} install=[{string.Join(',', install.Select(c => c.Id))}] remove=[{string.Join(',', remove)}]");
        try
        {
            if (WindowsIntegration.IsAppRunning(state.InstallDirectory))
                throw new SetupException(InstallerText.T("errors.appRunning"));

            var staged = await FetchAsync(install, staging, ct);

            Operation?.Invoke(InstallerText.T("progress.extract", ("file", "…")));
            var installer = new PackageInstaller(state.InstallDirectory, log.Write);
            var result = installer.Apply(existing, staged, manifest.App.Version, InstallKind.Installer, state.AllUsers, remove,
                (done, total, file) =>
                {
                    if (done % 10 == 0 || done == total) Operation?.Invoke(InstallerText.T("progress.extract", ("file", file)));
                }, ct);
            foreach (var c in install) Component?.Invoke(new ComponentProgress(c.Id, 1, InstallerText.T("progress.done")));

            Operation?.Invoke(InstallerText.T("progress.integrate"));
            var installedBytes = manifest.Components.Where(c => state.Selection.Contains(c.Id)).Sum(c => c.InstalledSizeBytes);
            integrated = true;
            Integrate(state, installedBytes);
            WritePreferences(state, result);
            log.Write("Setup finished.");
            return new InstallOutcome(OutcomeKind.Succeeded, clock.Elapsed, installedBytes, null);
        }
        catch (OperationCanceledException)
        {
            log.Write("Cancelled by the user; rolled back.");
            if (integrated && existing is null) RollbackFreshInstall(state);
            return new InstallOutcome(OutcomeKind.Cancelled, clock.Elapsed, 0, null);
        }
        catch (Exception ex)
        {
            log.Write("FAILED: " + ex);
            if (integrated && existing is null) RollbackFreshInstall(state);
            var message = ex switch
            {
                ChecksumMismatchException => InstallerText.T("errors.checksum"),
                SetupException => ex.Message,
                _ => ex.Message,
            };
            return new InstallOutcome(OutcomeKind.Failed, clock.Elapsed, 0, message);
        }
        finally
        {
            Operation?.Invoke(InstallerText.T("progress.cleanup"));
            TryDeleteDirectory(staging);
        }
    }

    private async Task<List<StagedComponent>> FetchAsync(IReadOnlyList<ComponentRelease> components, string staging, CancellationToken ct)
    {
        Directory.CreateDirectory(staging);
        var stats = new TransferStats(components.Sum(c => c.SizeBytes));
        long completed = 0;
        var staged = new List<StagedComponent>();
        using var http = ManifestClient.CreateHttpClient(TimeSpan.FromMinutes(30));
        var downloader = new Downloader(http);
        foreach (var c in components) Component?.Invoke(new ComponentProgress(c.Id, 0, InstallerText.T("progress.waiting")));

        foreach (var component in components)
        {
            ct.ThrowIfCancellationRequested();
            var name = component.Name.For(InstallerText.Language);
            var target = Path.Combine(staging, component.Id + ".zip");
            var status = InstallerText.T(offline is null ? "progress.download" : "progress.copy", ("name", name));
            Operation?.Invoke(status);
            log.Write($"{(offline is null ? "Downloading" : "Copying")} {component.Id} {component.Version} ({component.SizeBytes} bytes)");
            var before = completed;
            void OnBytes(long bytes)
            {
                Overall?.Invoke(stats.Report(before + bytes, name));
                Component?.Invoke(new ComponentProgress(component.Id,
                    component.SizeBytes > 0 ? Math.Min(1, (double)bytes / component.SizeBytes) : 0, status));
            }

            if (offline is not null) await offline.CopyAsync(component, target, OnBytes, ct);
            else await downloader.DownloadAsync(component, target, OnBytes, ct);

            completed += component.SizeBytes;
            Component?.Invoke(new ComponentProgress(component.Id, 1, InstallerText.T("progress.verify", ("name", name))));
            staged.Add(new StagedComponent(component.Id, component.Version, target));
        }

        Overall?.Invoke(stats.Report(completed));
        return staged;
    }

    private void Integrate(WizardState state, long installedBytes)
    {
        var dir = state.InstallDirectory;
        CopySelf(dir);
        WindowsIntegration.RegisterUninstall(dir, state.AllUsers, manifest.App.Version, installedBytes);

        var exe = Path.Combine(dir, WindowsIntegration.AppExe);
        var desktop = WindowsIntegration.DesktopShortcutPath(state.AllUsers);
        var startMenu = WindowsIntegration.StartMenuShortcutPath(state.AllUsers);
        if (state.DesktopShortcut) WindowsIntegration.CreateShortcut(desktop, exe, dir);
        else WindowsIntegration.DeleteFile(desktop);
        if (state.StartMenuShortcut) WindowsIntegration.CreateShortcut(startMenu, exe, dir);
        else WindowsIntegration.DeleteFile(startMenu);

        if (state.FileAssociations) WindowsIntegration.RegisterFileAssociations(dir, state.AllUsers);
        else WindowsIntegration.UnregisterFileAssociations(state.AllUsers);

        var cliInstalled = state.Selection.Contains(ComponentIds.Cli);
        if (state.AddToPath && cliInstalled) WindowsIntegration.AddToPath(dir, state.AllUsers);
        else WindowsIntegration.RemoveFromPath(dir, state.AllUsers);
        log.Write("Windows integration done.");
    }

    /// <summary>The installed copy of setup is the uninstaller / maintenance tool ("Apps &amp; Features").</summary>
    private void CopySelf(string installDir)
    {
        var self = Environment.ProcessPath;
        var target = Path.Combine(installDir, WindowsIntegration.InstallerExe);
        if (self is null || string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return;
        File.Copy(self, target, overwrite: true);
    }

    /// <summary>Initial settings chosen in setup (language, automatic update check); applied by the app on first start.</summary>
    private static void WritePreferences(WizardState state, InstallState result)
    {
        var next = result with { Preferences = new SetupPreferences(state.Language, state.AutoUpdateCheck) };
        next.Save(state.InstallDirectory);
    }

    private void RollbackFreshInstall(WizardState state)
    {
        log.Write("Removing a partially registered fresh install.");
        try
        {
            var current = InstallState.TryLoad(state.InstallDirectory);
            if (current is not null) new PackageInstaller(state.InstallDirectory, log.Write).RemoveAll(current);
            RemoveIntegration(state.InstallDirectory, state.AllUsers);
            WindowsIntegration.DeleteFile(Path.Combine(state.InstallDirectory, WindowsIntegration.InstallerExe));
        }
        catch (Exception ex)
        {
            log.Write("Rollback problem: " + ex.Message);
        }
    }

    public static void RemoveIntegration(string installDir, bool allUsers)
    {
        WindowsIntegration.DeleteFile(WindowsIntegration.DesktopShortcutPath(allUsers));
        WindowsIntegration.DeleteFile(WindowsIntegration.StartMenuShortcutPath(allUsers));
        WindowsIntegration.UnregisterFileAssociations(allUsers);
        WindowsIntegration.RemoveFromPath(installDir, allUsers);
        WindowsIntegration.UnregisterUninstall(allUsers);
    }

    /// <summary>
    /// Uninstall (section 15): removes exactly the files listed in install.json, the Windows
    /// entries and optionally the user's data folder. Npcap is never touched.
    /// </summary>
    public static void Uninstall(string installDir, bool allUsers, bool deleteUserData, SetupLog log)
    {
        if (WindowsIntegration.IsAppRunning(installDir)) throw new SetupException(InstallerText.T("uninstall.running"));
        var state = InstallState.TryLoad(installDir);
        var installer = new PackageInstaller(installDir, log.Write);
        if (state is not null) installer.RemoveAll(state);
        RemoveIntegration(installDir, allUsers);
        TryDeleteDirectory(Path.Combine(installDir, ".pw-backup"));
        if (deleteUserData)
        {
            var data = AppPaths.Detect(installDir).DataDirectory;
            log.Write("Deleting user data: " + data);
            TryDeleteDirectory(data);
        }

        log.Write("Uninstalled.");
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // leftovers in %TEMP% are cleaned by Windows
        }
    }
}

public sealed class SetupException(string message) : Exception(message);
