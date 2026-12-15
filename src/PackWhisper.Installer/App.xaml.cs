using System.Diagnostics;
using System.Windows;
using PackWhisper.Deployment;
using PackWhisper.Installer.Setup;
using PackWhisper.Installer.UI;
using PackWhisper.Installer.Windows;

namespace PackWhisper.Installer;

/// <summary>
/// Command line:
///   (none)                 install / maintenance wizard
///   --uninstall            uninstall page (from "Apps &amp; Features")
///   --state &lt;file&gt;         continue after the elevated relaunch
///   --offline &lt;dir&gt;        use an offline full package from another folder
///   --selftest [manifest] report   headless check used by the release workflow
///   /S or --silent [--accept-license] [--dir d] [--all-users] [--components a,b] [--full]
///                          unattended install or update; add --uninstall to remove (see docs/SILENT_INSTALL.md)
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        if (args.Length > 0 && args[0] == "--selftest")
        {
            Shutdown(SelfTest.Run(args.Length > 2 ? args[1] : null, args.Length > 2 ? args[2] : args.Length > 1 ? args[1] : "selftest.txt"));
            return;
        }
        var silent = SilentOptions.Parse(args);
        var uninstall = args.Contains("--uninstall");
        var state = Arg(args, "--state") is { } statePath ? WizardState.TryLoad(statePath) : null;
        state ??= new WizardState();
        if (Arg(args, "--offline") is { } offline) state.OfflineDirectory = offline;
        InstallerText.Language = state.Language;

        // The uninstaller lives in the folder it deletes: run from a temporary copy instead.
        if (uninstall && RunsFromInstallFolder())
        {
            var temp = Path.Combine(Path.GetTempPath(), $"PackWhisper-uninstall-{Guid.NewGuid():N}.exe");
            File.Copy(NetCompat.ProcessPath, temp);
            if (SetupContext.Relaunch(args, elevate: false, executable: temp))
            {
                Shutdown();
                return;
            }
        }

        var context = new SetupContext { State = state };
        context.Log.Write($"Setup {PackWhisper.Core.Branding.AppInfo.DisplayVersion} started: {string.Join(" ", args)} elevated={WindowsIntegration.IsElevated()}");
        if (silent is not null)
        {
            _ = RunSilentAsync(silent, state, context);
            return;
        }

        var window = new WizardWindow(context, args);
        MainWindow = window;
        window.Show();
        if (uninstall)
        {
            context.DetectExisting();
            context.State.Mode = WizardMode.Uninstall;
            window.ShowUninstall();
        }
        else
        {
            window.Start(state.ResumeAtPage);
        }
    }

    private async Task RunSilentAsync(SilentOptions options, WizardState state, SetupContext context)
    {
        var code = SilentExitCodes.Failed;
        try { code = await SilentSetup.RunAsync(options, state, context); }
        catch (Exception ex) { context.Log.Write("Unattended setup failed: " + ex); }
        context.Log.Write($"Exit code {code}.");
        Shutdown(code);
    }

    private static string? Arg(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static bool RunsFromInstallFolder()
    {
        var self = NetCompat.ProcessPath;
        return self is not null && WindowsIntegration.FindExisting() is { } existing
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(self))?.TrimEnd('\\'), existing.Directory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// After uninstall: removes the installed copy of setup (and this temporary copy) a few seconds
    /// after exit, plus the install folder if it is empty by then.
    /// </summary>
    public static void ScheduleInstallerCleanup(string installDir)
    {
        var installed = Path.Combine(installDir, WindowsIntegration.InstallerExe);
        var self = NetCompat.ProcessPath ?? "";
        var script = $"/c ping 127.0.0.1 -n 4 > nul & del /f /q \"{installed}\" & del /f /q \"{Path.Combine(installDir, SetupContext.OptionsFile)}\" & rd \"{installDir}\"";
        if (self.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) script += $" & del /f /q \"{self}\"";
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", script) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // leftovers are harmless
        }
    }
}
