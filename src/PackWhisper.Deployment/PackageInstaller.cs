using PackWhisper.Core.Compat;
using System.IO.Compression;

namespace PackWhisper.Deployment;

/// <summary>A downloaded, verified component archive ready to install.</summary>
public sealed record StagedComponent(string Id, string Version, string ZipPath);

/// <summary>
/// Installs component ZIPs into the application folder as one transaction (section 14):
/// 1. every file that will be overwritten or removed is moved to a backup folder,
/// 2. new files are extracted,
/// 3. on any error the new files are deleted and the backup is moved back.
/// ZIP entries are relative to the install root; entries escaping it ("zip slip") are rejected.
/// </summary>
public sealed class PackageInstaller
{
    private readonly string _root;
    private readonly Action<string>? _log;

    public PackageInstaller(string installDirectory, Action<string>? log = null)
    {
        _root = Path.GetFullPath(installDirectory);
        _log = log;
    }

    /// <summary>Applies <paramref name="components"/>; returns the new install state. Throws after rolling back on failure.</summary>
    public InstallState Apply(InstallState? current, IReadOnlyList<StagedComponent> components, string newAppVersion,
        InstallKind kind, bool allUsers, IReadOnlyCollection<string>? removeComponents = null,
        Action<int, int, string>? onFile = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_root);
        var backup = Path.Combine(_root, ".pw-backup", DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        var transaction = new Transaction(_root, backup, _log);
        var state = current ?? new InstallState { AppVersion = newAppVersion, Kind = kind, AllUsers = allUsers };
        var components_ = state.Components.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        try
        {
            // Remove the files of components that are replaced or uninstalled.
            var replaced = components.Select(c => c.Id).Concat(removeComponents ?? []).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var id in replaced)
            {
                if (!components_.TryGetValue(id, out var old)) continue;
                foreach (var file in old.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    transaction.Remove(SafePath(file));
                }

                components_.Remove(id);
            }

            var total = components.Sum(c => CountEntries(c.ZipPath));
            var done = 0;
            foreach (var component in components)
            {
                var files = new List<string>();
                using var zip = ZipFile.OpenRead(component.ZipPath);
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith("/")) continue; // directory entry
                    var relative = Normalize(entry.FullName);
                    var target = SafePath(relative);
                    transaction.Write(target, entry.ExtractToFile);
                    files.Add(relative);
                    onFile?.Invoke(++done, total, relative);
                }

                components_[component.Id] = new InstalledComponent(component.Id, component.Version, files);
                _log?.Invoke($"Installed component {component.Id} {component.Version} ({files.Count} files)");
            }

            // A self-contained app without its runtime files cannot start. Better to undo the update than to ship that.
            VerifyRuntimePresent();

            var next = state with
            {
                AppVersion = newAppVersion,
                Kind = kind,
                AllUsers = allUsers,
                Components = components_.Values.OrderBy(c => c.Id).ToList(),
            };
            next.Save(_root);
            transaction.Commit();
            return next;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Install failed, rolling back: {ex.Message}");
            transaction.Rollback();
            throw;
        }
    }

    /// <summary>
    /// When the install is self-contained (its runtimeconfig lists includedFrameworks) the host needs hostpolicy.dll and
    /// coreclr.dll next to the exe. An update that lost them (for example a component that moved out of core) is rolled back.
    /// </summary>
    internal void VerifyRuntimePresent()
    {
        var config = Path.Combine(_root, "PackWhisper.runtimeconfig.json");
        if (!File.Exists(config) || File.ReadAllText(config).IndexOf("includedFrameworks", StringComparison.Ordinal) < 0) return;
        foreach (var required in new[] { "hostpolicy.dll", "coreclr.dll", "System.Private.CoreLib.dll" })
        {
            if (!File.Exists(Path.Combine(_root, required)))
            {
                throw new InvalidDataException($"The update would leave the install without {required}; it was undone.");
            }
        }
    }

    /// <summary>Removes every file listed in <paramref name="state"/> (uninstall). Empty folders are pruned.</summary>
    public void RemoveAll(InstallState state)
    {
        foreach (var file in state.Components.SelectMany(c => c.Files).Append(InstallState.FileName))
        {
            var path = SafePath(Normalize(file));
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException ex)
            {
                _log?.Invoke($"Could not delete {file}: {ex.Message}");
            }
        }

        PruneEmptyDirectories(_root);
    }

    internal static string Normalize(string entry) => entry.Replace('\\', '/').TrimStart('/');

    /// <summary>Resolves a relative path inside the install root; rejects "../" escapes and absolute paths.</summary>
    internal string SafePath(string relative)
    {
        var full = Path.GetFullPath(Path.Combine(_root, relative));
        var rootWithSep = _root.EndsWith(Path.DirectorySeparatorChar.ToString()) ? _root : _root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSep, NetCompat.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Archive entry escapes the install folder: {relative}");
        }

        return full;
    }

    private static int CountEntries(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return zip.Entries.Count(e => !e.FullName.EndsWith("/"));
    }

    private static void PruneEmptyDirectories(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Records every change so it can be undone.</summary>
    private sealed class Transaction(string root, string backupDir, Action<string>? log)
    {
        private readonly List<(string Original, string Backup)> _moved = new();
        private readonly List<string> _created = new();

        public void Remove(string path)
        {
            if (!File.Exists(path)) return;
            Backup(path);
        }

        public void Write(string path, Action<string, bool> extract)
        {
            if (File.Exists(path)) Backup(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            extract(path, false);
            _created.Add(path);
        }

        private void Backup(string path)
        {
            var relative = NetCompat.GetRelativePath(root, path);
            var target = Path.Combine(backupDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            NetCompat.MoveFile(path, target, overwrite: true);
            _moved.Add((path, target));
        }

        public void Rollback()
        {
            foreach (var created in _created)
            {
                try { if (File.Exists(created)) File.Delete(created); }
                catch (Exception ex) { log?.Invoke($"Rollback: could not delete {created}: {ex.Message}"); }
            }

            for (var i = _moved.Count - 1; i >= 0; i--)
            {
                var (original, backup) = _moved[i];
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                    NetCompat.MoveFile(backup, original, overwrite: true);
                }
                catch (Exception ex) { log?.Invoke($"Rollback: could not restore {original}: {ex.Message}"); }
            }

            DeleteBackup();
        }

        public void Commit() => DeleteBackup();

        private void DeleteBackup()
        {
            try
            {
                if (Directory.Exists(backupDir)) Directory.Delete(backupDir, recursive: true);
                var parent = Path.GetDirectoryName(backupDir)!;
                if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
