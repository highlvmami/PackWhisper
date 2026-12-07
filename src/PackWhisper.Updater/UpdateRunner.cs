using System.Diagnostics;
using System.Security.Principal;
using PackWhisper.Deployment;

namespace PackWhisper.Updater;

internal sealed class UpdateRunner(UpdatePlan plan, UpdaterLog log)
{
    public const int Success = 0;
    public const int RolledBack = 1;
    public const int AppStillRunning = 3;

    public int Run()
    {
        if (!WaitForApp())
        {
            log.Write("The app did not exit in time; nothing was changed.");
            RecordResult(succeeded: false, error: "app-still-running");
            Restart(UpdaterProtocol.UpdateFailedArgument, "app-still-running");
            return AppStillRunning;
        }

        var installer = new PackageInstaller(plan.InstallDirectory, log.Write);
        try
        {
            var current = InstallState.TryLoad(plan.InstallDirectory);
            installer.Apply(current, plan.Components, plan.NewVersion, plan.Kind, plan.AllUsers);
            log.Write("Update applied.");
            RecordResult(succeeded: true, error: null);
            Restart(UpdaterProtocol.UpdatedFromArgument, plan.PreviousVersion);
            CleanupStaging();
            return Success;
        }
        catch (Exception ex)
        {
            // PackageInstaller already restored the backup.
            log.Write($"Update failed and was rolled back: {ex}");
            RecordResult(succeeded: false, error: ex.GetType().Name + ": " + ex.Message);
            Restart(UpdaterProtocol.UpdateFailedArgument, ex.GetType().Name);
            return RolledBack;
        }
    }

    private void RecordResult(bool succeeded, string? error)
    {
        var dataDirectory = PackWhisper.Core.Branding.AppPaths.Detect(plan.InstallDirectory).DataDirectory;
        var pending = PendingUpdate.TryPeek(dataDirectory)
            ?? new PendingUpdate { FromVersion = plan.PreviousVersion, ToVersion = plan.NewVersion };
        try
        {
            (pending with { Succeeded = succeeded, Error = error }).Save(dataDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not record the result: {ex.Message}");
        }
    }

    private bool WaitForApp()
    {
        if (plan.WaitForProcessId <= 0) return true;
        try
        {
            using var process = Process.GetProcessById(plan.WaitForProcessId);
            return process.WaitForExit(TimeSpan.FromSeconds(60));
        }
        catch (ArgumentException)
        {
            return true; // already gone
        }
    }

    private void Restart(string argument, string value)
    {
        var exe = Path.Combine(plan.InstallDirectory, plan.RestartExecutable);
        if (!File.Exists(exe))
        {
            log.Write($"Cannot restart: {exe} not found.");
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows() && IsElevated())
            {
                // We may run elevated (install under Program Files). Starting the app through
                // explorer.exe gives it the user's normal, non-elevated token again.
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = false });
            }
            else
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = plan.InstallDirectory };
                start.ArgumentList.Add(argument);
                start.ArgumentList.Add(value);
                Process.Start(start);
            }
        }
        catch (Exception ex)
        {
            log.Write($"Restart failed: {ex.Message}");
        }
    }

    private static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private void CleanupStaging()
    {
        foreach (var component in plan.Components)
        {
            try { File.Delete(component.ZipPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
