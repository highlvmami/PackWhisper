using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using PackWhisper.Core.Branding;

namespace PackWhisper.Installer.Windows;

/// <summary>
/// Everything setup registers with Windows (section 15): the "Apps &amp; Features" entry,
/// shortcuts, file associations and the PATH entry for the CLI. Per-user installs write to
/// HKCU and need no UAC; all-users installs write to HKLM.
/// </summary>
public static class WindowsIntegration
{
    public const string AppExe = "PackWhisper.exe";
    public const string CliExe = "pwhisper.exe";
    public const string InstallerExe = "PackWhisper.Installer.exe";

    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PackWhisper";
    private const string MachineEnvironment = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    /// <summary>ProgIDs and the extensions they open. Existing defaults are respected: we only take over unclaimed extensions.</summary>
    private static readonly (string ProgId, string Description, string[] Extensions)[] Associations =
    [
        ("PackWhisper.Capture", "Packet capture", [".pcap", ".pcapng"]),
        ("PackWhisper.Session", "PackWhisper session", [".pwsession"]),
        ("PackWhisper.Scenario", "PackWhisper scenario", [".pwscenario"]),
        ("PackWhisper.Pack", "PackWhisper content pack", [".pwpack"]),
    ];

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public sealed record ExistingInstall(string Directory, bool AllUsers, string? Version);

    /// <summary>Finds an existing installation through its uninstall entry (per-user first).</summary>
    public static ExistingInstall? FindExisting()
    {
        foreach (var (hive, allUsers) in new[] { (Registry.CurrentUser, false), (Registry.LocalMachine, true) })
        {
            using var key = hive.OpenSubKey(UninstallKeyPath);
            if (key?.GetValue("InstallLocation") is string dir && Directory.Exists(dir))
                return new ExistingInstall(dir, allUsers, key.GetValue("DisplayVersion") as string);
        }

        return null;
    }

    public static void RegisterUninstall(string installDir, bool allUsers, string version, long installedBytes)
    {
        using var key = Root(allUsers).CreateSubKey(UninstallKeyPath);
        var installer = Path.Combine(installDir, InstallerExe);
        key.SetValue("DisplayName", AppInfo.ProductName);
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", AppInfo.Publisher);
        key.SetValue("DisplayIcon", Path.Combine(installDir, AppExe) + ",0");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("URLInfoAbout", $"https://github.com/{AppInfo.UpdateRepository}");
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, installedBytes / 1024), RegistryValueKind.DWord);
        key.SetValue("UninstallString", $"\"{installer}\" --uninstall");
        key.SetValue("ModifyPath", $"\"{installer}\"");
        key.SetValue("NoRepair", 0, RegistryValueKind.DWord);
    }

    public static void UnregisterUninstall(bool allUsers) => Root(allUsers).DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);

    public static string StartMenuShortcutPath(bool allUsers) => Path.Combine(
        Environment.GetFolderPath(allUsers ? Environment.SpecialFolder.CommonPrograms : Environment.SpecialFolder.Programs),
        AppInfo.ProductName + ".lnk");

    public static string DesktopShortcutPath(bool allUsers) => Path.Combine(
        Environment.GetFolderPath(allUsers ? Environment.SpecialFolder.CommonDesktopDirectory : Environment.SpecialFolder.DesktopDirectory),
        AppInfo.ProductName + ".lnk");

    /// <summary>Creates a .lnk through the WScript.Shell COM object (no extra dependency).</summary>
    public static void CreateShortcut(string shortcutPath, string target, string workingDirectory)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
            dynamic link = shell.CreateShortcut(shortcutPath);
            link.TargetPath = target;
            link.WorkingDirectory = workingDirectory;
            link.IconLocation = target + ",0";
            link.Description = AppInfo.ProductName;
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    public static void DeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort: a leftover shortcut is harmless
        }
    }

    public static void RegisterFileAssociations(string installDir, bool allUsers)
    {
        var exe = Path.Combine(installDir, AppExe);
        using var classes = Root(allUsers).CreateSubKey(@"Software\Classes");
        foreach (var (progId, description, extensions) in Associations)
        {
            using (var prog = classes.CreateSubKey(progId))
            {
                prog.SetValue("", description);
                using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", exe + ",0");
                using var command = prog.CreateSubKey(@"shell\open\command");
                command.SetValue("", $"\"{exe}\" \"%1\"");
            }

            foreach (var ext in extensions)
            {
                using var extKey = classes.CreateSubKey(ext);
                // Do not steal an extension another program (e.g. Wireshark) already owns; "Open with" still lists us.
                if (extKey.GetValue("") is not string current || string.IsNullOrEmpty(current)) extKey.SetValue("", progId);
                using var openWith = extKey.CreateSubKey("OpenWithProgids");
                openWith.SetValue(progId, Array.Empty<byte>(), RegistryValueKind.None);
            }
        }

        NotifyAssociationsChanged();
    }

    public static void UnregisterFileAssociations(bool allUsers)
    {
        using var classes = Root(allUsers).OpenSubKey(@"Software\Classes", writable: true);
        if (classes is null) return;
        foreach (var (progId, _, extensions) in Associations)
        {
            classes.DeleteSubKeyTree(progId, throwOnMissingSubKey: false);
            foreach (var ext in extensions)
            {
                using var extKey = classes.OpenSubKey(ext, writable: true);
                if (extKey is null) continue;
                using (var openWith = extKey.OpenSubKey("OpenWithProgids", writable: true)) openWith?.DeleteValue(progId, throwOnMissingValue: false);
                if (extKey.GetValue("") as string == progId) extKey.DeleteValue("", throwOnMissingValue: false);
            }
        }

        NotifyAssociationsChanged();
    }

    public static void AddToPath(string directory, bool allUsers) => EditPath(allUsers, entries =>
    {
        if (!entries.Contains(directory, StringComparer.OrdinalIgnoreCase)) entries.Add(directory);
    });

    public static void RemoveFromPath(string directory, bool allUsers) => EditPath(allUsers, entries =>
        entries.RemoveAll(e => string.Equals(e.TrimEnd('\\'), directory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));

    private static void EditPath(bool allUsers, Action<List<string>> edit)
    {
        using var key = allUsers
            ? Registry.LocalMachine.OpenSubKey(MachineEnvironment, writable: true)
            : Registry.CurrentUser.CreateSubKey("Environment");
        if (key is null) return;
        // Read unexpanded so %SystemRoot% style entries survive the round trip.
        var current = key.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        var kind = key.GetValueNames().Contains("Path") ? key.GetValueKind("Path") : RegistryValueKind.ExpandString;
        var entries = current.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        edit(entries);
        key.SetValue("Path", string.Join(";", entries), kind);
        BroadcastEnvironmentChange();
    }

    public static void OpenFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>
    /// Starts the installed app as the normal user. When setup runs elevated, going through
    /// explorer.exe drops the admin token so the app does not run as administrator by accident.
    /// </summary>
    public static void LaunchApp(string installDir)
    {
        var exe = Path.Combine(installDir, AppExe);
        if (IsElevated()) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = true });
        else Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = installDir });
    }

    public static bool IsAppRunning(string installDir)
    {
        var exe = Path.Combine(installDir, AppExe);
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppExe)))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    return true; // cannot inspect (other user / elevated): assume it's ours to be safe
                }
            }
        }

        return false;
    }

    private static RegistryKey Root(bool allUsers) => allUsers ? Registry.LocalMachine : Registry.CurrentUser;

    private static void NotifyAssociationsChanged() => SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);

    private static void BroadcastEnvironmentChange() =>
        SendMessageTimeout(new IntPtr(0xffff) /* HWND_BROADCAST */, 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "Environment",
            0x0002 /* SMTO_ABORTIFHUNG */, 2000, out _);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, string lParam, int flags, int timeout, out IntPtr result);
}
