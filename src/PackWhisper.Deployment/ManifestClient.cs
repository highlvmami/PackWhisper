using System.Net.Http.Json;
using System.Text.Json.Serialization;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Settings;

namespace PackWhisper.Deployment;

/// <summary>
/// Fetches manifest.json from GitHub Releases.
/// Stable: the fixed "latest manifest" address <c>/releases/latest/download/manifest.json</c>.
/// Beta: newest release including pre-releases, via the GitHub REST API.
/// </summary>
public sealed class ManifestClient(HttpClient http, string repository)
{
    public const string ManifestAssetName = "manifest.json";

    public static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        // GitHub requires a User-Agent; it identifies the app only, never the user.
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.ProductName}/{AppInfo.Version.ToString(3)}");
        return client;
    }

    public static string LatestManifestUrl(string repository) =>
        $"https://github.com/{repository}/releases/latest/download/{ManifestAssetName}";

    public async Task<UpdateManifest> GetAsync(UpdateChannel channel, CancellationToken ct)
    {
        var url = channel == UpdateChannel.Beta
            ? await NewestManifestUrlAsync(ct).ConfigureAwait(false) ?? LatestManifestUrl(repository)
            : LatestManifestUrl(repository);
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        return UpdateManifest.Parse(json);
    }

    private async Task<string?> NewestManifestUrlAsync(CancellationToken ct)
    {
        var releases = await http.GetFromJsonAsync<GitHubRelease[]>(
            $"https://api.github.com/repos/{repository}/releases?per_page=10", ct).ConfigureAwait(false);
        return releases?
            .Where(r => !r.Draft)
            .Select(r => (Release: r, Version: SemVersion.TryParse(r.TagName, out var v) ? v : null))
            .Where(x => x.Version is not null)
            .OrderByDescending(x => x.Version)
            .Select(x => x.Release.Assets.FirstOrDefault(a => a.Name == ManifestAssetName)?.BrowserDownloadUrl)
            .FirstOrDefault(u => u is not null);
    }

    private sealed record GitHubRelease(
        [property: JsonPropertyName("tag_name")] string TagName,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("assets")] GitHubAsset[] Assets);

    private sealed record GitHubAsset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string BrowserDownloadUrl);
}
