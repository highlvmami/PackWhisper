namespace PackWhisper.Deployment;

/// <summary>
/// Hand-over contract between the app and PackWhisper.Updater.exe: the app writes
/// <c>update-plan.json</c> next to the downloaded archives and starts the updater with
/// <c>--plan &lt;path&gt;</c>, then exits.
/// </summary>
public sealed record UpdatePlan
{
    public required string InstallDirectory { get; init; }
    public required string NewVersion { get; init; }
    public required string PreviousVersion { get; init; }
    public required List<StagedComponent> Components { get; init; }
    /// <summary>Process to wait for before touching files (the running app).</summary>
    public int WaitForProcessId { get; init; }
    /// <summary>Executable to start after a successful (or rolled back) update, relative to the install folder.</summary>
    public required string RestartExecutable { get; init; }
    public InstallKind Kind { get; init; }
    public bool AllUsers { get; init; }

    public const string FileName = "update-plan.json";

    public void Save(string path) =>
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(this, UpdateManifest.JsonOptions));

    public static UpdatePlan Load(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(path), UpdateManifest.JsonOptions)
        ?? throw new InvalidDataException("Empty update plan.");
}

/// <summary>Exit codes and arguments shared by the app and the updater.</summary>
public static class UpdaterProtocol
{
    public const string UpdaterExecutable = "PackWhisper.Updater.exe";
    public const string UpdatedFromArgument = "--updated-from";
    public const string UpdateFailedArgument = "--update-failed";
}

/// <summary>
/// <c>pending-update.json</c> in the data folder. Written by the app before it hands over to
/// the updater; the updater fills in the result; the app reads (and deletes) it on the next
/// start to show "What's new" or the failure reason. A file works even when the updater has
/// to restart the app through explorer.exe, which cannot pass arguments.
/// </summary>
public sealed record PendingUpdate
{
    public const string FileName = "pending-update.json";

    public required string FromVersion { get; init; }
    public required string ToVersion { get; init; }
    public LocalizedText? Changelog { get; init; }
    /// <summary>null = updater has not finished yet.</summary>
    public bool? Succeeded { get; init; }
    public string? Error { get; init; }

    public void Save(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        File.WriteAllText(Path.Combine(dataDirectory, FileName), System.Text.Json.JsonSerializer.Serialize(this, UpdateManifest.JsonOptions));
    }

    public static PendingUpdate? TryTake(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, FileName);
        if (!File.Exists(path)) return null;
        try
        {
            var value = System.Text.Json.JsonSerializer.Deserialize<PendingUpdate>(File.ReadAllText(path), UpdateManifest.JsonOptions);
            File.Delete(path);
            return value;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static PendingUpdate? TryPeek(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, FileName);
        try
        {
            return File.Exists(path)
                ? System.Text.Json.JsonSerializer.Deserialize<PendingUpdate>(File.ReadAllText(path), UpdateManifest.JsonOptions)
                : null;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
