using AppUp;
using Microsoft.Extensions.Options;

namespace LinkStorage.Web.Services.Updates;

public interface IUpdateService
{
    UpdateStatus GetStatus();
    UpdateStatus SaveSettings(UpdateSettingsInput input);
    Task<UpdateStatus> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task<UpdateStatus> DownloadUpdateAsync(CancellationToken cancellationToken = default);
    Task<UpdateStatus> InstallUpdateAsync(CancellationToken cancellationToken = default);
}

public sealed class UpdateService : IUpdateService
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private readonly SemaphoreSlim _downloadGate = new(1, 1);
    private readonly IUpdater _updater;
    private readonly UpdateSettingsStore _settingsStore;
    private readonly UpdaterOptions _updaterOptions;
    private readonly IUpdateInstallLauncher _installLauncher;
    private readonly IUpdateShutdownScheduler _shutdownScheduler;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UpdateService> _logger;

    private bool _checkInProgress;
    private bool? _checkSucceeded;
    private string? _checkMessage;
    private DateTimeOffset? _lastCheckedAt;
    private ReleaseInfo? _latestRelease;
    private bool _updateAvailable;

    private bool _downloadInProgress;
    private double _downloadProgress;
    private bool? _downloadSucceeded;
    private string? _downloadFilePath;
    private string? _downloadVersion;
    private string? _downloadError;
    private DownloadedUpdate? _downloadedUpdate;

    private bool _installInProgress;
    private bool _installScheduled;
    private string? _installMessage;
    private string? _installError;

    public UpdateService(
        IUpdater updater,
        UpdateSettingsStore settingsStore,
        IOptions<UpdaterOptions> updaterOptions,
        IUpdateInstallLauncher installLauncher,
        IUpdateShutdownScheduler shutdownScheduler,
        IConfiguration configuration,
        ILogger<UpdateService> logger)
    {
        _updater = updater;
        _settingsStore = settingsStore;
        _updaterOptions = updaterOptions.Value;
        _installLauncher = installLauncher;
        _shutdownScheduler = shutdownScheduler;
        _configuration = configuration;
        _logger = logger;
    }

    public UpdateStatus GetStatus()
    {
        UpdateSettings settings = _settingsStore.Get();
        lock (_sync)
        {
            return BuildStatusLocked(settings);
        }
    }

    public UpdateStatus SaveSettings(UpdateSettingsInput input)
    {
        _settingsStore.Save(input);
        return GetStatus();
    }

    public async Task<UpdateStatus> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        await _checkGate.WaitAsync(cancellationToken);
        try
        {
            lock (_sync)
            {
                _checkInProgress = true;
            }

            UpdateCheckResult result;
            try
            {
                result = await _updater.CheckForUpdatesAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                lock (_sync)
                {
                    _checkInProgress = false;
                }

                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Update check failed.");
                result = UpdateCheckResult.Failed(exception.Message);
            }

            lock (_sync)
            {
                _checkInProgress = false;
                _lastCheckedAt = DateTimeOffset.UtcNow;
                _checkSucceeded = result.Succeeded;
                _checkMessage = result.Message ?? (result.Succeeded ? null : "Update check failed.");

                if (result.Succeeded)
                {
                    _latestRelease = result.LatestRelease;
                    _updateAvailable = result.IsUpdateAvailable;
                    if (!result.IsUpdateAvailable || _latestRelease is null)
                    {
                        _updateAvailable = false;
                        ClearDownloadLocked();
                    }
                    else if (_downloadedUpdate is not null && _downloadVersion != ReleaseVersion(_latestRelease))
                    {
                        ClearDownloadLocked();
                    }
                }
            }

            return GetStatus();
        }
        finally
        {
            _checkGate.Release();
        }
    }

    public async Task<UpdateStatus> DownloadUpdateAsync(CancellationToken cancellationToken = default)
    {
        bool needsCheck;
        lock (_sync)
        {
            needsCheck = _checkSucceeded is null || !_updateAvailable || _latestRelease is null;
        }

        if (needsCheck)
        {
            await CheckForUpdatesAsync(cancellationToken);
        }

        ReleaseInfo release;
        lock (_sync)
        {
            if (!_updateAvailable || _latestRelease is null)
            {
                string message = _checkSucceeded == false && !string.IsNullOrWhiteSpace(_checkMessage)
                    ? $"No update is available to download: {_checkMessage}"
                    : "No update is available to download.";
                throw new BadRequestException(message);
            }

            release = _latestRelease;
        }

        await _downloadGate.WaitAsync(cancellationToken);
        try
        {
            lock (_sync)
            {
                if (!_updateAvailable || _latestRelease is null)
                {
                    throw new BadRequestException("No update is available to download.");
                }

                release = _latestRelease;
                _downloadInProgress = true;
                _downloadProgress = 0;
                _downloadSucceeded = null;
                _downloadFilePath = null;
                _downloadVersion = null;
                _downloadError = null;
                _downloadedUpdate = null;
            }

            try
            {
                UpdateSettings settings = _settingsStore.Get();
                string folder = _settingsStore.ResolveDownloadFolder(settings.DownloadFolder);
                Directory.CreateDirectory(folder);
                ReleaseAsset? asset = SelectAsset(release);
                string assetName = asset?.Name ?? $"LinkStorage-{ReleaseVersion(release)}-win-x64.zip";
                string destination = Path.Combine(folder, Path.GetFileName(assetName));
                IProgress<double> progress = new InlineProgress(value =>
                {
                    lock (_sync)
                    {
                        _downloadProgress = Math.Clamp(value, 0d, 1d);
                    }
                });

                DownloadResult result = await _updater.DownloadLatestAsync(destination, progress, cancellationToken);
                lock (_sync)
                {
                    _downloadInProgress = false;
                    _downloadSucceeded = result.Succeeded;
                    if (result.Succeeded)
                    {
                        _downloadProgress = 1;
                        _downloadFilePath = result.FilePath;
                        _downloadedUpdate = result.Update;
                        _downloadVersion = result.Update is { } update
                            ? ReleaseVersion(update.Release)
                            : ReleaseVersion(release);
                        _downloadError = null;
                    }
                    else
                    {
                        _downloadProgress = 0;
                        _downloadError = result.Error ?? "Download failed.";
                    }
                }
            }
            catch (OperationCanceledException)
            {
                lock (_sync)
                {
                    _downloadInProgress = false;
                    _downloadProgress = 0;
                    _downloadSucceeded = false;
                    _downloadError = "Download was cancelled.";
                }

                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Update download failed.");
                lock (_sync)
                {
                    _downloadInProgress = false;
                    _downloadProgress = 0;
                    _downloadSucceeded = false;
                    _downloadError = exception.Message;
                }
            }

            return GetStatus();
        }
        finally
        {
            _downloadGate.Release();
        }
    }

    public async Task<UpdateStatus> InstallUpdateAsync(CancellationToken cancellationToken = default)
    {
        bool needsDownload;
        lock (_sync)
        {
            needsDownload = _downloadedUpdate is null
                || _downloadSucceeded != true
                || !File.Exists(_downloadedUpdate.FilePath);
        }

        if (needsDownload)
        {
            await DownloadUpdateAsync(cancellationToken);
        }

        DownloadedUpdate update;
        lock (_sync)
        {
            if (_downloadedUpdate is null || _downloadSucceeded != true)
            {
                throw new BadRequestException(_downloadError ?? "The update could not be downloaded.");
            }

            if (!File.Exists(_downloadedUpdate.FilePath))
            {
                throw new BadRequestException("The downloaded update file no longer exists. Download it again.");
            }

            if (_installScheduled || _installInProgress)
            {
                return BuildStatusLocked(_settingsStore.Get());
            }

            update = _downloadedUpdate;
            _installInProgress = true;
            _installError = null;
        }

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new BadRequestException("Installing updates is supported on Windows only.");
            }

            _installLauncher.Launch(update);
            lock (_sync)
            {
                _installInProgress = false;
                _installScheduled = true;
                _installMessage = $"Installing update {ReleaseVersion(update.Release)} and restarting.";
                _installError = null;
            }

            int delayMilliseconds = _configuration.GetValue("UpdateSettings:RestartDelayMilliseconds", 1000);
            _shutdownScheduler.ScheduleShutdown(TimeSpan.FromMilliseconds(Math.Max(0, delayMilliseconds)));
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Update install failed.");
            lock (_sync)
            {
                _installInProgress = false;
                _installScheduled = false;
                _installMessage = null;
                _installError = exception.Message;
            }
        }

        return GetStatus();
    }

    private UpdateStatus BuildStatusLocked(UpdateSettings settings)
    {
        var settingsStatus = new UpdateSettingsStatus(
            settings.CheckMode,
            settings.CheckIntervalMinutes,
            settings.NotificationsEnabled,
            settings.DownloadFolder,
            _settingsStore.DefaultDownloadFolder);

        UpdateReleaseStatus? releaseStatus = null;
        if (_latestRelease is not null && _updateAvailable)
        {
            ReleaseAsset? asset = SelectAsset(_latestRelease);
            releaseStatus = new UpdateReleaseStatus(
                ReleaseVersion(_latestRelease),
                _latestRelease.TagName,
                _latestRelease.Name,
                _latestRelease.Body,
                _latestRelease.HtmlUrl,
                _latestRelease.PublishedAt,
                asset?.Name,
                asset?.Size ?? 0);
        }

        var checkStatus = new UpdateCheckStatus(
            _checkInProgress,
            _checkSucceeded,
            _checkMessage,
            _updateAvailable,
            _lastCheckedAt);
        var downloadStatus = new UpdateDownloadStatus(
            _downloadInProgress,
            _downloadProgress,
            _downloadSucceeded,
            _downloadFilePath,
            _downloadVersion,
            _downloadError);
        var installStatus = new UpdateInstallStatus(
            _installInProgress,
            _installScheduled,
            _installMessage,
            _installError);

        return new UpdateStatus(
            _updaterOptions.CurrentVersion ?? string.Empty,
            settingsStatus,
            checkStatus,
            releaseStatus,
            downloadStatus,
            installStatus);
    }

    private void ClearDownloadLocked()
    {
        _downloadInProgress = false;
        _downloadProgress = 0;
        _downloadSucceeded = null;
        _downloadFilePath = null;
        _downloadVersion = null;
        _downloadError = null;
        _downloadedUpdate = null;
    }

    private ReleaseAsset? SelectAsset(ReleaseInfo release)
    {
        string prefix = _updaterOptions.AssetPrefix ?? string.Empty;
        string rid = _updaterOptions.Rid ?? string.Empty;
        List<ReleaseAsset> candidates = release.Assets
            .Where(asset => !string.IsNullOrWhiteSpace(asset.Name))
            .ToList();

        if (prefix.Length > 0)
        {
            candidates = candidates
                .Where(asset => asset.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        if (rid.Length > 0)
        {
            ReleaseAsset? ridMatch = candidates
                .FirstOrDefault(asset => asset.Name.Contains(rid, StringComparison.OrdinalIgnoreCase));
            if (ridMatch is not null)
            {
                return ridMatch;
            }
        }

        return candidates[0];
    }

    private string ReleaseVersion(ReleaseInfo release)
    {
        string prefix = _updaterOptions.TagPrefix ?? string.Empty;
        string tag = release.TagName ?? string.Empty;
        if (prefix.Length > 0 && tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return tag[prefix.Length..];
        }

        return tag.TrimStart('v', 'V');
    }

    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
