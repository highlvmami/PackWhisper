using System.IO.Compression;
using System.Security.Cryptography;
using PackWhisper.Deployment;

namespace PackWhisper.Deployment.Tests;

internal static class TestData
{
    public const string Hash = "0000000000000000000000000000000000000000000000000000000000000000";

    public static ComponentRelease Component(string id, string version = "1.0.0", bool required = false, bool recommended = false,
        long size = 1000, long installed = 3000, string? sha = null) => new()
    {
        Id = id,
        Name = new LocalizedText(id + "-tr", id + "-en"),
        Version = version,
        Required = required,
        Recommended = recommended,
        Url = $"https://example.test/download/packwhisper-{id}-{version}.zip",
        SizeBytes = size,
        InstalledSizeBytes = installed,
        Sha256 = sha ?? Hash,
    };

    public static UpdateManifest Manifest(string appVersion = "1.0.0", string? minSupported = null, params ComponentRelease[] components) => new()
    {
        App = new AppReleaseInfo { Version = appVersion, MinSupportedVersion = minSupported },
        Installer = new InstallerReleaseInfo { Version = appVersion, Url = "https://example.test/setup.exe", Sha256 = Hash },
        Components = components.Length > 0
            ? components
            : [Component("core", appVersion, required: true, recommended: true), Component("lessons", appVersion, recommended: true), Component("ctf", appVersion)],
    };

    public static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pw-deploy-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string Zip(string dir, string name, params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entryPath, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entryPath).Open());
            writer.Write(content);
        }

        return path;
    }

    public static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
}
