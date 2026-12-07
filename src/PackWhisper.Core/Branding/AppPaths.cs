namespace PackWhisper.Core.Branding;

/// <summary>
/// Where the app keeps its own data (settings DB, logs). Installed builds use
/// <c>%LocalAppData%\PackWhisper</c>; a portable build (H5) has a <c>portable.flag</c>
/// file next to the executable and keeps everything in <c>.\data</c>.
/// </summary>
public sealed class AppPaths
{
    public const string PortableMarkerFile = "portable.flag";

    public AppPaths(string dataDirectory, bool isPortable)
    {
        DataDirectory = dataDirectory;
        IsPortable = isPortable;
    }

    public string DataDirectory { get; }
    public bool IsPortable { get; }
    public string LogDirectory => Path.Combine(DataDirectory, "logs");
    public string DatabasePath => Path.Combine(DataDirectory, "packwhisper.db");
    public string CrashReportDirectory => Path.Combine(DataDirectory, "crash-reports");

    public static AppPaths Detect(string? baseDirectory = null)
    {
        baseDirectory ??= AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(baseDirectory, PortableMarkerFile)))
        {
            return new AppPaths(Path.Combine(baseDirectory, "data"), isPortable: true);
        }

        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(root, AppInfo.ProductName), isPortable: false);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
