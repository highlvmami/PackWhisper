using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using PackWhisper.Server.Hosting;
using Serilog;

namespace PackWhisper.Desktop;

/// <summary>Desktop-only actions requested by the web UI through the local API.</summary>
internal sealed class DesktopShell : IDesktopShell
{
    public bool IsDesktop => true;

    /// <summary>
    /// Relaunches the app with the "runas" verb (UAC prompt) and closes this instance.
    /// Returns false if the user declined the prompt.
    /// </summary>
    public Task<bool> RestartAsAdministratorAsync()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return Task.FromResult(false);
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
        }
        catch (Win32Exception ex)
        {
            Log.Information("Elevated restart declined: {Message}", ex.Message);
            return Task.FromResult(false);
        }

        Application.Current.Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
        return Task.FromResult(true);
    }

    public bool LaunchUpdaterAndExit(string updaterPath, string planPath, bool elevate)
    {
        try
        {
            var start = new ProcessStartInfo(updaterPath)
            {
                UseShellExecute = true, // required for the "runas" verb
                Verb = elevate ? "runas" : string.Empty,
                WorkingDirectory = Path.GetDirectoryName(updaterPath)!,
            };
            start.ArgumentList.Add("--plan");
            start.ArgumentList.Add(planPath);
            Process.Start(start);
        }
        catch (Win32Exception ex)
        {
            Log.Warning(ex, "Updater could not be started (UAC declined?)");
            return false;
        }

        Log.Information("Updater started; closing the app");
        Application.Current.Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
        return true;
    }

    public void OpenExternal(Uri url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            Log.Warning(ex, "Could not open external URL");
        }
    }
}
