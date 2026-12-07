using System.Diagnostics;
using PackWhisper.Core.Branding;
using PackWhisper.Deployment;
using PackWhisper.Updater;

// PackWhisper.Updater --plan <update-plan.json>
var planIndex = Array.IndexOf(args, "--plan");
if (planIndex < 0 || planIndex + 1 >= args.Length)
{
    Console.Error.WriteLine("Usage: PackWhisper.Updater --plan <update-plan.json>");
    return 2;
}

var plan = UpdatePlan.Load(args[planIndex + 1]);
var log = new UpdaterLog(AppPaths.Detect(plan.InstallDirectory).LogDirectory);
log.Write($"Updating {plan.PreviousVersion} -> {plan.NewVersion} in {plan.InstallDirectory}");

var exitCode = new UpdateRunner(plan, log).Run();
log.Write($"Finished with exit code {exitCode}");
return exitCode;
