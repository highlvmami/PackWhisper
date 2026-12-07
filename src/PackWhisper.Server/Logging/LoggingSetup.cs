using PackWhisper.Core.Branding;
using Serilog;
using Serilog.Events;

namespace PackWhisper.Server.Logging;

/// <summary>
/// Structured logging with Serilog: daily rolling files, 14 kept, 10 MB cap each.
/// Rule (H3 / section 12): log events, states and errors — never packet bytes, payloads,
/// DNS names, URLs or other user traffic. Code reviews should reject any log call that
/// passes packet content.
/// </summary>
public static class LoggingSetup
{
    public static Serilog.ILogger CreateLogger(AppPaths paths, bool verbose = false)
    {
        Directory.CreateDirectory(paths.LogDirectory);
        return new LoggerConfiguration()
            .MinimumLevel.Is(verbose ? LogEventLevel.Debug : LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("App", AppInfo.ProductName)
            .Enrich.WithProperty("Version", AppInfo.DisplayVersion)
            .WriteTo.File(
                Path.Combine(paths.LogDirectory, "packwhisper-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                fileSizeLimitBytes: 10 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .WriteTo.Console(restrictedToMinimumLevel: LogEventLevel.Warning)
            .CreateLogger();
    }

    /// <summary>
    /// Writes a crash report to the crash-reports folder and returns its path. Only called
    /// when the user clicks "Save error report"; nothing is ever sent automatically.
    /// </summary>
    public static string WriteCrashReport(AppPaths paths, Exception exception)
    {
        Directory.CreateDirectory(paths.CrashReportDirectory);
        var file = Path.Combine(paths.CrashReportDirectory, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(file, $"""
            {AppInfo.ProductName} {AppInfo.DisplayVersion}
            Time: {DateTimeOffset.Now:O}
            OS: {Environment.OSVersion} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})
            .NET: {Environment.Version}

            {exception}
            """);
        return file;
    }
}
