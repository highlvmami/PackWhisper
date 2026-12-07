using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    /// <summary>Small (16 px) shell icon of an executable, encoded as PNG (A5).</summary>
    public byte[]? GetFileIconPng(string path)
    {
        const uint ShgfiIcon = 0x100, ShgfiSmallIcon = 0x1;
        var info = new ShFileInfo();
        try
        {
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiSmallIcon) == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var png = new MemoryStream();
            encoder.Save(png);
            return png.ToArray();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            if (info.hIcon != IntPtr.Zero) DestroyIcon(info.hIcon);
        }
    }

    /// <summary>Native open dialog (P16): returns a real path so the file can be reopened from "Son dosyalar".</summary>
    public Task<string?> PickCaptureFileAsync() =>
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Capture files (*.pcap;*.pcapng;*.cap;*.pwsession)|*.pcap;*.pcapng;*.cap;*.pwsession|All files (*.*)|*.*",
                CheckFileExists = true,
            };
            return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
        }).Task;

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
