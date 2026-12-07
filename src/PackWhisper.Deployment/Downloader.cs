using PackWhisper.Core.Compat;
using System.Security.Cryptography;

namespace PackWhisper.Deployment;

/// <summary>
/// Downloads files over HTTPS and verifies their SHA-256 while streaming. A file whose
/// hash does not match is deleted and never installed.
/// </summary>
public sealed class Downloader(HttpClient http)
{
    public const int BufferSize = 81920;

    /// <summary>Downloads <paramref name="item"/> to <paramref name="destination"/>; reports cumulative bytes via <paramref name="onBytes"/>.</summary>
    public async Task DownloadAsync(IDownloadable item, string destination, Action<long>? onBytes, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        using var response = await http.GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        string actual;
        using (var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
        {
            actual = await CopyAndHashAsync(source, target, onBytes, ct).ConfigureAwait(false);
        }

        if (!string.Equals(actual, item.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(destination);
            throw new ChecksumMismatchException(item.Url, item.Sha256, actual);
        }
    }

    /// <summary>Copies a stream while computing its SHA-256 (hex, lower case).</summary>
    public static async Task<string> CopyAndHashAsync(Stream source, Stream target, Action<long>? onBytes, CancellationToken ct)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
        {
            sha.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
            total += read;
            onBytes?.Invoke(total);
        }

        return NetCompat.ToHex(sha.GetHashAndReset()).ToLowerInvariant();
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken ct = default)
    {
        using var stream = File.OpenRead(path);
        return NetCompat.ToHex(await NetCompat.Sha256Async(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
    }
}

public sealed class ChecksumMismatchException(string url, string expected, string actual)
    : Exception($"SHA-256 mismatch for {url}: expected {expected}, got {actual}.")
{
    public string Url { get; } = url;
}
