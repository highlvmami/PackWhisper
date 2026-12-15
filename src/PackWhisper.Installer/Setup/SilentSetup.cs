using PackWhisper.Core.Branding;
using PackWhisper.Deployment;
using PackWhisper.Installer.Windows;

namespace PackWhisper.Installer.Setup;

/// <summary>Unattended install, update and uninstall (item 27). No window; the result is the process exit code and the setup log.</summary>
public static class SilentSetup
{
    public static async Task<int> RunAsync(SilentOptions o, WizardState state, SetupContext ctx)
    {
        var log = ctx.Log;
        if (o.Unknown.Count > 0)
        {
            log.Write("Unknown arguments: " + string.Join(" ", o.Unknown));
            return SilentExitCodes.BadArguments;
        }

        ctx.DetectExisting();
        if (o.Uninstall) return Uninstall(o, ctx);

        if (!o.AcceptLicense && ctx.Existing is null)
        {
            log.Write("The license must be accepted with --accept-license (the MIT license is in the LICENSE file).");
            return SilentExitCodes.LicenseNotAccepted;
        }

        await ctx.LoadManifestAsync(CancellationToken.None);
        var manifest = ctx.Manifest;
        if (manifest is null)
        {
            log.Write("No release information available: " + ctx.ManifestError);
            return SilentExitCodes.NoManifest;
        }

        if (ctx.Existing is not null)
        {
            ctx.LoadSavedOptions();
            state.Mode = WizardMode.Update;
        }
        else
        {
            state.AllUsers = o.AllUsers;
            state.InstallDirectory = o.InstallDirectory ?? SetupPlanner.DefaultInstallDirectory(o.AllUsers, AppInfo.ProductName);
            state.Selection = o.Components is { } ids
                ? SetupPlanner.Select(manifest, SetupType.Custom, ids).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : SetupPlanner.Select(manifest, o.Full ? SetupType.Full : SetupType.Recommended).ToHashSet(StringComparer.OrdinalIgnoreCase);
            state.DesktopShortcut = o.DesktopShortcut;
            state.StartMenuShortcut = o.StartMenuShortcut;
            state.FileAssociations = o.FileAssociations;
            state.AddToPath = o.AddToPath;
        }

        state.LicenseAccepted = true;
        state.NpcapSkipped = true;
        state.LaunchAfterInstall = o.Launch;
        if (o.Language is "tr" or "en") state.Language = o.Language;

        if ((state.AllUsers || !SetupContext.CanWrite(state.InstallDirectory)) && !WindowsIntegration.IsElevated())
        {
            log.Write("Installing for all users, or into this folder, needs an administrator. Start the setup elevated.");
            return SilentExitCodes.NeedsAdministrator;
        }

        var engine = new InstallEngine(manifest, ctx.Offline, log);
        var outcome = await Task.Run(() => engine.RunAsync(state, ctx.ExistingState, CancellationToken.None));
        if (outcome.Kind != OutcomeKind.Succeeded)
        {
            log.Write("Setup failed: " + outcome.Error);
            return SilentExitCodes.Failed;
        }

        ctx.SaveOptions();
        log.Write($"Installed {AppInfo.ProductName} to {state.InstallDirectory}. Npcap is not installed by an unattended setup.");
        if (o.Launch) WindowsIntegration.LaunchApp(state.InstallDirectory);
        return SilentExitCodes.Success;
    }

    private static int Uninstall(SilentOptions o, SetupContext ctx)
    {
        var existing = ctx.Existing;
        if (existing is null)
        {
            ctx.Log.Write("Nothing is installed.");
            return SilentExitCodes.NothingInstalled;
        }

        if (existing.AllUsers && !WindowsIntegration.IsElevated())
        {
            ctx.Log.Write("Removing an all-users installation needs an administrator.");
            return SilentExitCodes.NeedsAdministrator;
        }

        try
        {
            InstallEngine.Uninstall(existing.Directory, existing.AllUsers, o.DeleteData, ctx.Log);
            App.ScheduleInstallerCleanup(existing.Directory);
            return SilentExitCodes.Success;
        }
        catch (Exception ex)
        {
            ctx.Log.Write("Uninstall failed: " + ex);
            return SilentExitCodes.Failed;
        }
    }
}
