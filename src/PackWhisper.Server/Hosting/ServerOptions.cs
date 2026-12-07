using PackWhisper.Core.Branding;

namespace PackWhisper.Server.Hosting;

public sealed class ServerOptions
{
    /// <summary>0 = pick a free port (default).</summary>
    public int Port { get; init; }

    /// <summary>Folder with wwwroot/, content/i18n/, branding/. Defaults to the app folder.</summary>
    public string ContentRoot { get; init; } = AppContext.BaseDirectory;

    /// <summary>Optional plugins folder (O1). Defaults to &lt;app&gt;/plugins.</summary>
    public string? PluginDirectory { get; init; }

    public required AppPaths Paths { get; init; }

    public IDesktopShell Shell { get; init; } = new HeadlessShell();

    /// <summary>Fixed token for tests; normally a fresh random token is generated per launch.</summary>
    public string? AccessToken { get; init; }

    /// <summary>Test hook: build the update service with a fake manifest source.</summary>
    public Func<IServiceProvider, Updates.UpdateService>? UpdateServiceFactory { get; init; }

    /// <summary>Use an in-memory SQLite database (tests).</summary>
    public bool InMemoryDatabase { get; init; }

    /// <summary>Folder holding install.json; defaults to the executable's folder.</summary>
    public string? InstallDirectory { get; init; }

    /// <summary>File passed on the command line (double-click on a .pcap/.pwsession, P16); the UI opens it once.</summary>
    public string? StartupFile { get; set; }
}
