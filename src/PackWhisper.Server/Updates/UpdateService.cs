using Microsoft.AspNetCore.SignalR;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Settings;
using PackWhisper.Deployment;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Hubs;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Updates;

public enum UpdatePhase { Idle, Checking, UpToDate, Available, Downloading, Verifying, Restarting, Offline, Error }

public sealed record UpdateProgressDto(long BytesDone, long BytesTotal, double BytesPerSecond, double ElapsedSeconds, double? RemainingSeconds, string? Item);

/// <summary>Everything the UI needs for the update dialog and the settings page (O3).</summary>
public sealed record UpdateStatusDto(
    UpdatePhase Phase,
    string CurrentVersion,
    string? LatestVersion,
    bool Mandatory,
    bool Skipped,
    LocalizedText? Changelog,
    long DownloadBytes,
    DateTimeOffset? LastCheck,
    UpdateChannel Channel,
    bool AutoCheck,
    bool CanInstall,
    string? CannotInstallReason,
    string? ErrorCode,
    UpdateProgressDto? Progress,
    PendingUpdate? JustUpdated);

/// <summary>
/// Version check and update download (section 14). Never blocks or breaks start-up: no internet
/// means "offline" silently. Installing hands over to PackWhisper.Updater and closes the app.
/// </summary>
public sealed class UpdateService
{
    private readonly ServerOptions _options;
    private readonly ISettingsStore _settings;
    private readonly SessionManager _sessions;
    private readonly IHubContext<CaptureHub> _hub;
    private readonly ILogger<UpdateService> _logger;
    private readonly Func<UpdateChannel, CancellationToken, Task<UpdateManifest>> _fetchManifest;
    private readonly HttpClient _downloadClient;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UpdatePhase _phase = UpdatePhase.Idle;
    private UpdateManifest? _manifest;
    private UpdateCheckResult? _result;
    private UpdateProgressDto? _progress;
    private string? _errorCode;
    private PendingUpdate? _justUpdated;

    public UpdateService(ServerOptions options, ISettingsStore settings, SessionManager sessions, IHubContext<CaptureHub> hub,
        ILogger<UpdateService> logger, Func<UpdateChannel, CancellationToken, Task<UpdateManifest>>? fetchManifest = null,
        HttpClient? downloadClient = null)
    {
        _options = options;
        _settings = settings;
        _sessions = sessions;
        _hub = hub;
        _logger = logger;
        var http = ManifestClient.CreateHttpClient(TimeSpan.FromSeconds(10));
        var client = new ManifestClient(http, AppInfo.UpdateRepository);
        _fetchManifest = fetchManifest ?? client.GetAsync;
        _downloadClient = downloadClient ?? ManifestClient.CreateHttpClient(TimeSpan.FromMinutes(30));
        _justUpdated = PendingUpdate.TryTake(options.Paths.DataDirectory) is { Succeeded: not null } done ? done : null;
    }

    public SemVersion CurrentVersion { get; init; } = SemVersion.FromVersion(AppInfo.Version);

    public string InstallDirectory { get; init; } = AppContext.BaseDirectory;

    /// <summary>Checks for an update. <paramref name="automatic"/> respects the "check on start" setting.</summary>
    public async Task<UpdateStatusDto> CheckAsync(bool automatic, CancellationToken ct = default)
    {
        var settings = await _settings.LoadAsync(ct);
        if (automatic && !settings.AutoUpdateCheck) return await GetStatusAsync(ct);

        await _gate.WaitAsync(ct);
        try
        {
            if (_phase is UpdatePhase.Downloading or UpdatePhase.Verifying or UpdatePhase.Restarting) return await GetStatusAsync(ct);
            SetPhase(UpdatePhase.Checking);
            try
            {
                _manifest = await _fetchManifest(settings.UpdateChannel, ct);
                _result = UpdatePlanner.Plan(_manifest, CurrentVersion, InstallState.TryLoad(InstallDirectory), settings.SkippedVersion);
                _errorCode = null;
                SetPhase(_result.UpdateAvailable || _result.SkippedByUser ? UpdatePhase.Available : UpdatePhase.UpToDate);
                await _settings.SaveAsync(settings with { LastUpdateCheck = DateTimeOffset.UtcNow }, ct);
                _logger.LogInformation("Update check: current {Current}, latest {Latest}", CurrentVersion, _result.Latest?.ToString() ?? CurrentVersion.ToString());
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
            {
                // No internet / GitHub unreachable: skip silently (never block the app).
                _logger.LogInformation("Update check skipped: {Reason}", ex.GetType().Name);
                SetPhase(UpdatePhase.Offline);
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "Invalid manifest");
                _errorCode = "update.errors.badManifest";
                SetPhase(UpdatePhase.Error);
            }
        }
        finally
        {
            _gate.Release();
        }

        return await GetStatusAsync(ct);
    }

    public async Task SkipAsync(CancellationToken ct = default)
    {
        if (_result?.Latest is null || _result.Mandatory) return;
        var settings = await _settings.LoadAsync(ct);
        await _settings.SaveAsync(settings with { SkippedVersion = _result.Latest.ToString() }, ct);
        _result = _result with { UpdateAvailable = false, SkippedByUser = true };
    }

    public void AcknowledgeWhatsNew() => _justUpdated = null;

    public async Task<UpdateStatusDto> GetStatusAsync(CancellationToken ct = default)
    {
        var settings = await _settings.LoadAsync(ct);
        var reason = CannotInstallReason();
        return new UpdateStatusDto(
            _phase,
            CurrentVersion.ToString(),
            _result?.Latest?.ToString(),
            _result?.Mandatory ?? false,
            _result?.SkippedByUser ?? false,
            _result?.Changelog,
            _result?.DownloadBytes ?? 0,
            settings.LastUpdateCheck,
            settings.UpdateChannel,
            settings.AutoUpdateCheck,
            reason is null && _result is { Latest: not null },
            reason,
            _errorCode,
            _progress,
            _justUpdated);
    }

    /// <summary>Null when installing is possible, otherwise an i18n key explaining why not.</summary>
    private string? CannotInstallReason()
    {
        var current = _sessions.Current;
        if (current is { Source.IsLive: true, State: SessionState.Running or SessionState.Paused })
            return "update.errors.captureRunning"; // section 14: never update during a capture
        if (InstallState.TryLoad(InstallDirectory) is null)
            return "update.errors.developmentBuild";
        if (!File.Exists(Path.Combine(InstallDirectory, UpdaterProtocol.UpdaterExecutable)))
            return "update.errors.updaterMissing";
        return null;
    }

    /// <summary>Downloads the changed components, verifies them and hands over to the updater.</summary>
    public async Task<UpdateStatusDto> InstallAsync(CancellationToken ct = default)
    {
        if (_manifest is null || _result?.Latest is null) return await GetStatusAsync(ct);
        if (CannotInstallReason() is { } reason)
        {
            _errorCode = reason;
            return await GetStatusAsync(ct);
        }

        await _gate.WaitAsync(ct);
        try
        {
            var staging = Path.Combine(_options.Paths.DataDirectory, "updates", _result.Latest.ToString());
            Directory.CreateDirectory(staging);
            var downloader = new Downloader(_downloadClient);
            var stats = new TransferStats(_result.DownloadBytes);
            long finished = 0;
            var staged = new List<StagedComponent>();
            SetPhase(UpdatePhase.Downloading);

            foreach (var component in _result.ComponentsToDownload)
            {
                var file = Path.Combine(staging, $"{component.Id}-{component.Version}.zip");
                var lastPush = DateTime.MinValue;
                await downloader.DownloadAsync(component, file, bytes =>
                {
                    var p = stats.Report(finished + bytes, $"{component.Id}.zip");
                    if (DateTime.UtcNow - lastPush < TimeSpan.FromMilliseconds(250)) return;
                    lastPush = DateTime.UtcNow;
                    _progress = new UpdateProgressDto(p.BytesDone, p.BytesTotal, p.BytesPerSecond, p.Elapsed.TotalSeconds, p.Remaining?.TotalSeconds, p.CurrentItem);
                    _ = PushAsync();
                }, ct);
                finished += component.SizeBytes;
                staged.Add(new StagedComponent(component.Id, component.Version, file));
            }

            SetPhase(UpdatePhase.Verifying); // SHA-256 was verified while streaming; nothing unverified reaches here
            var updater = CopyUpdater(staging);
            var installed = InstallState.TryLoad(InstallDirectory)!;
            var planPath = Path.Combine(staging, UpdatePlan.FileName);
            new UpdatePlan
            {
                InstallDirectory = InstallDirectory,
                NewVersion = _result.Latest.ToString(),
                PreviousVersion = CurrentVersion.ToString(),
                Components = staged,
                WaitForProcessId = Environment.ProcessId,
                RestartExecutable = Path.GetFileName(Environment.ProcessPath ?? "PackWhisper.exe"),
                Kind = installed.Kind,
                AllUsers = installed.AllUsers,
            }.Save(planPath);
            new PendingUpdate { FromVersion = CurrentVersion.ToString(), ToVersion = _result.Latest.ToString(), Changelog = _result.Changelog }
                .Save(_options.Paths.DataDirectory);

            SetPhase(UpdatePhase.Restarting);
            await PushAsync();
            var elevate = !IsWritable(InstallDirectory);
            _logger.LogInformation("Handing over to the updater (elevated: {Elevated})", elevate);
            if (!_options.Shell.LaunchUpdaterAndExit(updater, planPath, elevate))
            {
                _errorCode = "update.errors.launchFailed";
                SetPhase(UpdatePhase.Error);
            }
        }
        catch (ChecksumMismatchException ex)
        {
            _logger.LogWarning(ex, "Checksum mismatch");
            _errorCode = "update.errors.checksum";
            SetPhase(UpdatePhase.Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Update download failed");
            _errorCode = "update.errors.download";
            SetPhase(UpdatePhase.Error);
        }
        finally
        {
            _progress = null;
            _gate.Release();
        }

        return await GetStatusAsync(ct);
    }

    /// <summary>Runs a temporary copy of the updater so it can replace its own files in the app folder.</summary>
    private string CopyUpdater(string staging)
    {
        var target = Path.Combine(staging, "updater");
        Directory.CreateDirectory(target);
        foreach (var pattern in new[] { "PackWhisper.Updater.*", "PackWhisper.Deployment.dll", "PackWhisper.Core.dll", "PackWhisper.Plugin.Abstractions.dll" })
        {
            foreach (var file in Directory.EnumerateFiles(InstallDirectory, pattern))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
            }
        }

        return Path.Combine(target, UpdaterProtocol.UpdaterExecutable);
    }

    private static bool IsWritable(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".pw-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private void SetPhase(UpdatePhase phase)
    {
        _phase = phase;
        _ = PushAsync();
    }

    private async Task PushAsync()
    {
        try
        {
            await _hub.Clients.All.SendAsync("update", await GetStatusAsync());
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not push update status");
        }
    }
}
