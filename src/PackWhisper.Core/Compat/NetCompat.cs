using System.Security.Cryptography;

namespace PackWhisper.Core.Compat;

/// <summary>
/// The few APIs that differ between .NET 8 (the app) and .NET Framework 4.8 (the setup
/// wizard, which is built for 4.8 so its download stays small). Shared code calls these.
/// </summary>
public static class NetCompat
{
#if SETUP_NETFX
    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    public static bool IsWindows => System.Environment.OSVersion.Platform == PlatformID.Win32NT;
    public static string ProcessPath => System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName;
#else
    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static string ProcessPath => Environment.ProcessPath!;
#endif

    public static double Clamp(double value, double min, double max) => value < min ? min : value > max ? max : value;
    public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

    /// <summary>Upper-case hex like Convert.ToHexString.</summary>
    public static string ToHex(byte[] bytes)
    {
        var chars = new char[bytes.Length * 2];
        const string digits = "0123456789ABCDEF";
        for (var i = 0; i < bytes.Length; i++)
        {
            chars[i * 2] = digits[bytes[i] >> 4];
            chars[i * 2 + 1] = digits[bytes[i] & 0xF];
        }

        return new string(chars);
    }

    public static async Task<byte[]> Sha256Async(Stream stream, CancellationToken cancellationToken = default)
    {
        using var sha = SHA256.Create();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
        {
            sha.TransformBlock(buffer, 0, read, null, 0);
        }

        sha.TransformFinalBlock(buffer, 0, 0);
        return sha.Hash!;
    }

    public static string GetRelativePath(string relativeTo, string path)
    {
#if SETUP_NETFX
        var root = Path.GetFullPath(relativeTo).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return full.Substring(root.Length);
        var uri = new Uri(root).MakeRelativeUri(new Uri(full));
        return Uri.UnescapeDataString(uri.ToString()).Replace('/', Path.DirectorySeparatorChar);
#else
        return Path.GetRelativePath(relativeTo, path);
#endif
    }

    public static void MoveFile(string source, string destination, bool overwrite)
    {
#if SETUP_NETFX
        if (overwrite && File.Exists(destination)) File.Delete(destination);
        File.Move(source, destination);
#else
        File.Move(source, destination, overwrite);
#endif
    }

    /// <summary>Command line quoting compatible with CommandLineToArgvW (what ArgumentList does).</summary>
    public static string JoinArguments(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
        var sb = new System.Text.StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') sb.Append('\\', backslashes * 2 + 1);
            else sb.Append('\\', backslashes);
            backslashes = 0;
            sb.Append(c);
        }

        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}
