using System.IO;
using System.Windows;
using System.Windows.Threading;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Localization;
using PackWhisper.Core.Settings;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Logging;
using Serilog;

namespace PackWhisper.Desktop;

/// <summary>
/// Start-up: logging → local server (127.0.0.1, random port + token) → main window.
/// Any unhandled error ends in a friendly dialog offering to save a crash report locally.
/// </summary>
public partial class App : Application
{
    private PackWhisperServer? _server;

    internal static AppPaths Paths { get; private set; } = null!;
    internal static LocalizationCatalog Texts { get; private set; } = new();
    internal static string Language { get; set; } = "tr";

    internal static string T(string key, IReadOnlyDictionary<string, string>? args = null) => Texts.Get(Language, key, args);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Paths = AppPaths.Detect();
        Paths.EnsureCreated();
        Log.Logger = LoggingSetup.CreateLogger(Paths, verbose: e.Args.Contains("--verbose"));
        Log.Information("{App} {Version} starting (portable: {Portable})", AppInfo.ProductName, AppInfo.DisplayVersion, Paths.IsPortable);
        Texts = LocalizationCatalog.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "content", "i18n"));
        HookCrashHandlers();

        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        try
        {
            var shell = new DesktopShell();
            // Double-clicking a .pcap/.pcapng/.pwsession starts the app with the file path (P16).
            var startupFile = e.Args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a));
            _server = await PackWhisperServer.StartAsync(new ServerOptions { Paths = Paths, Shell = shell, StartupFile = startupFile }, Log.Logger);
            var settings = await _server.Services.GetRequiredServiceSafe<ISettingsStore>().LoadAsync();
            Language = settings.Language;
            await CheckForUpdatesAsync(window, settings.AutoUpdateCheck);
            await window.ShowUiAsync(_server.LaunchUri, settings.OpenInBrowser);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Start-up failed");
            ShowCrashDialog(ex, T("desktop.serverFailed", new Dictionary<string, string> { ["detail"] = ex.Message }));
            Shutdown(1);
        }
    }

    /// <summary>
    /// Section 14: check the manifest while the splash says "checking version…", but never
    /// delay start-up by more than a few seconds. The check keeps running in the background
    /// and the web UI shows the update dialog when it finishes.
    /// </summary>
    private async Task CheckForUpdatesAsync(MainWindow window, bool enabled)
    {
        if (!enabled || _server is null) return;
        window.SetSplashText(T("update.checking"));
        var check = _server.Services.GetRequiredServiceSafe<PackWhisper.Server.Updates.UpdateService>().CheckAsync(automatic: true);
        try
        {
            await check.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (TimeoutException)
        {
            Log.Information("Update check still running in the background");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Update check failed");
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_server is not null) await _server.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Error while stopping the server");
        }

        Log.Information("Exited with code {Code}", e.ApplicationExitCode);
        await Log.CloseAndFlushAsync();
        base.OnExit(e);
    }

    private void HookCrashHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Unhandled UI exception");
            ShowCrashDialog(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                Log.Fatal(ex, "Unhandled exception");
                Dispatcher.Invoke(() => ShowCrashDialog(ex));
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };
    }

    /// <summary>Asks before saving a crash report; nothing is ever sent automatically.</summary>
    internal static void ShowCrashDialog(Exception exception, string? headline = null)
    {
        var text = (headline ?? T("desktop.crashTitle")) + "\n\n" + T("desktop.crashBody");
        var answer = MessageBox.Show(text, AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Error);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            var path = LoggingSetup.WriteCrashReport(Paths, exception);
            MessageBox.Show(T("desktop.crashSaved", new Dictionary<string, string> { ["path"] = path }), AppInfo.ProductName);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not write crash report");
        }
    }
}

internal static class ServiceProviderExtensions
{
    public static T GetRequiredServiceSafe<T>(this IServiceProvider services) where T : notnull =>
        (T)(services.GetService(typeof(T)) ?? throw new InvalidOperationException($"{typeof(T).Name} missing"));
}
