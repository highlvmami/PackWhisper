namespace PackWhisper.Server.Hosting;

/// <summary>
/// Things only the desktop window can do. The server calls them through this interface,
/// so it runs unchanged in tests or when the UI is opened in a normal browser.
/// </summary>
public interface IDesktopShell
{
    /// <summary>True when hosted inside the WPF/WebView2 window.</summary>
    bool IsDesktop { get; }

    /// <summary>Restart the app elevated (UAC) — needed when Npcap is in "administrators only" mode (H2).</summary>
    Task<bool> RestartAsAdministratorAsync();

    /// <summary>Open a URL in the default browser (e.g. the Npcap download page).</summary>
    void OpenExternal(Uri url);

    /// <summary>
    /// Starts the updater with <c>--plan</c> (elevated via UAC if the install folder is not
    /// writable) and closes the app (O3). Returns false if the updater could not be started.
    /// </summary>
    bool LaunchUpdaterAndExit(string updaterPath, string planPath, bool elevate);

    /// <summary>Icon of an executable as PNG (application icons in the connection list, A5). Null when unavailable.</summary>
    byte[]? GetFileIconPng(string path) => null;

    /// <summary>Native "Open" dialog for capture files (P16: gives a real path, so the file can be reopened from the recent list).</summary>
    Task<string?> PickCaptureFileAsync() => Task.FromResult<string?>(null);
}

/// <summary>Used when there is no desktop window (tests, headless).</summary>
public sealed class HeadlessShell : IDesktopShell
{
    public bool IsDesktop => false;
    public Task<bool> RestartAsAdministratorAsync() => Task.FromResult(false);
    public void OpenExternal(Uri url) { }
    public bool LaunchUpdaterAndExit(string updaterPath, string planPath, bool elevate) => false;
}
