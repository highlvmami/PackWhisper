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
}

/// <summary>Used when there is no desktop window (tests, headless).</summary>
public sealed class HeadlessShell : IDesktopShell
{
    public bool IsDesktop => false;
    public Task<bool> RestartAsAdministratorAsync() => Task.FromResult(false);
    public void OpenExternal(Uri url) { }
}
