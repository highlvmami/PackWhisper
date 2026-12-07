using PackWhisper.Capture.Npcap;
using PackWhisper.Deployment;

namespace PackWhisper.Installer.Setup;

/// <summary>
/// `PackWhisper-Setup.exe --selftest &lt;manifest.json&gt; &lt;report.txt&gt;`: exercises everything that
/// depends on the embedded libraries (JSON, hashing, i18n, the Npcap probe) without showing a
/// window. The release workflow runs it on Windows before publishing, so a broken
/// .NET Framework build never reaches users.
/// </summary>
public static class SelfTest
{
    public static int Run(string? manifestPath, string reportPath)
    {
        var lines = new List<string>();
        try
        {
            if (manifestPath is not null && File.Exists(manifestPath))
            {
                var manifest = UpdateManifest.Parse(File.ReadAllText(manifestPath));
                lines.Add($"manifest app={manifest.App.Version} components={manifest.Components.Count}");
            }

            var dir = Path.Combine(Path.GetTempPath(), "pw-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var state = new InstallState { AppVersion = "1.2.3" };
            state.Save(dir);
            lines.Add("state " + (InstallState.TryLoad(dir)?.AppVersion ?? "null"));
            var file = Path.Combine(dir, "x.bin");
            File.WriteAllText(file, "abc");
            lines.Add("sha256 " + Downloader.HashFileAsync(file).GetAwaiter().GetResult());
            lines.Add("version " + SemVersion.Parse("1.2.3-beta.1").CompareTo(SemVersion.Parse("1.2.3")));
            lines.Add("i18n " + InstallerText.T("title"));
            lines.Add("npcap " + NpcapDetector.Detect().State);
            Directory.Delete(dir, recursive: true);
            File.WriteAllLines(reportPath, lines);
            return 0;
        }
        catch (Exception ex)
        {
            lines.Add("FAILED " + ex);
            File.WriteAllLines(reportPath, lines);
            return 1;
        }
    }
}
