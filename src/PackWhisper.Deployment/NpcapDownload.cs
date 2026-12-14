using System.Text.RegularExpressions;

namespace PackWhisper.Deployment;

/// <summary>
/// Finds the current Npcap installer on the official npcap.com page so the wizard can download it on the user's
/// computer. Npcap is never bundled or installed silently: the downloaded installer is started normally, so its own
/// licence window and options appear and the user decides.
/// </summary>
public static class NpcapDownload
{
    public const string HomePage = "https://npcap.com/";

    /// <summary>Pages tried in order: the home page, then the plain file listing of the download folder.</summary>
    public static readonly string[] Pages = { HomePage, "https://npcap.com/dist/" };

    private static readonly Regex Link = new(@"(?<![\w.-])npcap-(\d+(?:\.\d+)+)\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The highest "npcap-x.y.exe" link on the page. SDK and OEM files do not match the pattern.</summary>
    public static (Version Version, string Url)? FindLatest(string html)
    {
        (Version Version, string Url)? best = null;
        foreach (Match m in Link.Matches(html ?? ""))
        {
            if (!Version.TryParse(m.Groups[1].Value, out var version)) continue;
            if (best is null || version > best.Value.Version) best = (version, $"https://npcap.com/dist/npcap-{m.Groups[1].Value}.exe");
        }
        return best;
    }

    /// <summary>Only the official host, over HTTPS, and only a plain Npcap installer file name.</summary>
    public static bool IsAllowedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == "npcap.com"
        && Regex.IsMatch(u.AbsolutePath, @"^/dist/npcap-\d+(\.\d+)+\.exe$");
}
