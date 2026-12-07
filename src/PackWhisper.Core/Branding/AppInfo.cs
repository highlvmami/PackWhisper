using System.Reflection;

namespace PackWhisper.Core.Branding;

/// <summary>
/// Product name, publisher and version. The values come from <c>Directory.Build.props</c>
/// (the single branding configuration point), so renaming the app never requires code changes.
/// </summary>
public static class AppInfo
{
    private static readonly Assembly Source = typeof(AppInfo).Assembly;

    public static string ProductName { get; } = Metadata("PwProductName") ?? "PackWhisper";

    public static string Publisher { get; } = Metadata("PwPublisher") ?? string.Empty;

    /// <summary>Semantic version, e.g. <c>0.1.0</c>.</summary>
    public static Version Version { get; } = Source.GetName().Version ?? new Version(0, 0, 0);

    /// <summary>Display version including the pre-release suffix, e.g. <c>0.1.0-stage1</c>.</summary>
    public static string DisplayVersion { get; } =
        Source.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Version.ToString(3);

    /// <summary>"owner/repo" on GitHub that publishes releases and manifest.json.</summary>
    public static string UpdateRepository { get; } = Metadata("PwUpdateRepository") ?? "highlvmami/packwhisper";

    /// <summary>Relative URL of the logo served by the local server (file lives in assets/branding).</summary>
    public const string LogoPath = "/branding/logo.svg";

    private static string? Metadata(string key) =>
        Source.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;
}
