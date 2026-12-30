using DistributedVault.Core;
using DistributedVault.Engine;
using LinkStorage.Web.Options;
using LinkStorage.Web.Services.Updates;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace LinkStorage.Web.Services.Backup;

public interface IBackupDelay
{
    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class SystemBackupDelay(TimeProvider timeProvider) : IBackupDelay
{
    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        delay <= TimeSpan.Zero
            ? Task.CompletedTask
            : Task.Delay(delay, timeProvider, cancellationToken);
}

public interface IBackupService
{
    BackupStatus GetStatus();
    BackupStatus SaveSettings(BackupSettingsInput input);
    void NotifyChanged();
    Task TryRestoreOnStartupAsync(CancellationToken cancellationToken = default);
    Task<BackupStatus> RestoreLatestAsync(CancellationToken cancellationToken = default);
    Task WaitForIdleAsync(CancellationToken cancellationToken = default);
}

public sealed class BackupService : IBackupService, IDisposable
{
    private const string DatabaseVaultPath = "linkstorage.db";
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromMinutes(2);

    private readonly object _sync = new();
    private readonly SemaphoreSlim _backupGate = new(1, 1);
    private readonly SemaphoreSlim _restoreGate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly BackupSettingsStore _settingsStore;
    private readonly IBackupVaultFactory _vaultFactory;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;
    private readonly UploadOptions _uploadOptions;
    private readonly IBackupRestartLauncher _restartLauncher;
    private readonly TimeProvider _timeProvider;
    private readonly IBackupDelay _delay;
    private readonly ILogger<BackupService> _logger;

    private long _changeSequence;
    private long _backedUpSequence;
    private bool _workerRunning;
    private Task? _workerTask;
    private bool _backupInProgress;
    private DateTimeOffset? _lastBackupAt;
    private bool? _lastBackupSucceeded;
    private string? _lastBackupError;
    private bool _restoreInProgress;
    private bool _restartScheduled;
    private DateTimeOffset? _lastRestoreAt;
    private bool? _lastRestoreSucceeded;
    private string? _lastRestoreError;

    public BackupService(
        BackupSettingsStore settingsStore,
        IBackupVaultFactory vaultFactory,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        IOptions<UploadOptions> uploadOptions,
        IBackupRestartLauncher restartLauncher,
        TimeProvider timeProvider,
        IBackupDelay delay,
        ILogger<BackupService> logger)
    {
        _settingsStore = settingsStore;
        _vaultFactory = vaultFactory;
        _configuration = configuration;
        _environment = environment;
        _uploadOptions = uploadOptions.Value;
        _restartLauncher = restartLauncher;
        _timeProvider = timeProvider;
        _delay = delay;
        _logger = logger;
    }

    public BackupStatus GetStatus()
    {
        BackupSettings settings = _settingsStore.Get();
        lock (_sync)
        {
            return BuildStatusLocked(settings);
        }
    }

    public BackupStatus SaveSettings(BackupSettingsInput input)
    {
        _settingsStore.Save(input);
        lock (_sync)
        {
            EnsureWorkerLocked();
        }

        return GetStatus();
    }

    public void NotifyChanged()
    {
        lock (_sync)
        {
            if (!BackupSettingsRules.IsEnabled(_settingsStore.Get()))
            {
                return;
            }

            _changeSequence++;
            EnsureWorkerLocked();
        }
    }

    public async Task TryRestoreOnStartupAsync(CancellationToken cancellationToken = default)
    {
        BackupSettings settings = _settingsStore.Get();
        if (!BackupSettingsRules.IsEnabled(settings))
        {
            return;
        }

        string connectionString = ResolveConnectionString();
        try
        {
            if (!await SqliteDatabase.IsEmptyAsync(connectionString, cancellationToken))
            {
                return;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Could not inspect local storage before startup restore.");
            return;
        }

        try
        {
            await RestoreInternalAsync(restart: false, cancellationToken);
            _logger.LogInformation("Restored link storage from the configured backup on startup.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                "Startup restore from backup failed. Local data was left untouched: {Error}",
                SanitizeError(exception.Message, settings));
        }
    }

    public Task<BackupStatus> RestoreLatestAsync(CancellationToken cancellationToken = default) =>
        RestoreInternalAsync(restart: true, cancellationToken);

    public async Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task? worker;
            lock (_sync)
            {
                worker = _workerRunning ? _workerTask : null;
            }

            if (worker is null)
            {
                return;
            }

            await worker.WaitAsync(cancellationToken);
        }
    }

    public void Dispose()
    {
        _disposeCts.Cancel();
        Task? worker;
        lock (_sync)
        {
            worker = _workerTask;
        }

        if (worker is not null)
        {
            try
            {
                if (!worker.Wait(TimeSpan.FromSeconds(5)))
                {
                    return;
                }
            }
            catch (AggregateException)
            {
            }
        }

        _disposeCts.Dispose();
        _backupGate.Dispose();
        _restoreGate.Dispose();
    }

    private BackupStatus BuildStatusLocked(BackupSettings settings) => new(
        BackupSettingsRules.IsEnabled(settings),
        _settingsStore.FilePath,
        BackupSettingsStore.ToStatus(settings),
        _backupInProgress,
        _changeSequence != _backedUpSequence,
        _lastBackupAt,
        _lastBackupSucceeded,
        _lastBackupError,
        _restoreInProgress,
        _restartScheduled,
        _lastRestoreAt,
        _lastRestoreSucceeded,
        _lastRestoreError);

    private void EnsureWorkerLocked()
    {
        if (_workerRunning)
        {
            return;
        }

        if (!BackupSettingsRules.IsEnabled(_settingsStore.Get()) || !PendingChangesLocked())
        {
            return;
        }

        _workerRunning = true;
        _workerTask = Task.Run(WorkerLoopAsync);
    }

    private bool PendingChangesLocked() => _changeSequence != _backedUpSequence;

    private TimeSpan ComputeDelayLocked(BackupSettings settings)
    {
        if (_lastBackupAt is null)
        {
            return TimeSpan.Zero;
        }

        DateTimeOffset due = _lastBackupAt.Value +
            TimeSpan.FromMinutes(settings.ThrottleIntervalMinutes);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return due > now ? due - now : TimeSpan.Zero;
    }

    private async Task WorkerLoopAsync()
    {
        try
        {
            while (true)
            {
                BackupSettings settings;
                TimeSpan delay;
                lock (_sync)
                {
                    settings = _settingsStore.Get();
                    if (!BackupSettingsRules.IsEnabled(settings) || !PendingChangesLocked())
                    {
                        _workerRunning = false;
                        _workerTask = null;
                        return;
                    }

                    delay = ComputeDelayLocked(settings);
                }

                if (delay > TimeSpan.Zero)
                {
                    try
                    {
                        await _delay.DelayAsync(delay, _disposeCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        lock (_sync)
                        {
                            _workerRunning = false;
                            _workerTask = null;
                        }

                        return;
                    }

                    continue;
                }

                bool succeeded = await ExecuteBackupAsync(settings, _disposeCts.Token);
                if (!succeeded && _disposeCts.IsCancellationRequested)
                {
                    lock (_sync)
                    {
                        _workerRunning = false;
                        _workerTask = null;
                    }

                    return;
                }
            }
        }
        catch (Exception exception)
        {
            lock (_sync)
            {
                _workerRunning = false;
                _workerTask = null;
            }

            _logger.LogError(exception, "Backup worker failed unexpectedly.");
        }
    }

    private async Task<bool> ExecuteBackupAsync(BackupSettings settings, CancellationToken cancellationToken)
    {
        long capturedSequence;
        lock (_sync)
        {
            capturedSequence = _changeSequence;
            _backupInProgress = true;
        }

        bool succeeded = false;
        string? error = null;
        try
        {
            await _backupGate.WaitAsync(cancellationToken);
            try
            {
                await using IBackupVaultConnection connection =
                    await _vaultFactory.ConnectAsync(settings, cancellationToken);
                await connection.Vault.SyncAsync(cancellationToken);
                await BackupDatabaseAsync(connection.Vault, cancellationToken);
                await UploadsBackup.SyncAsync(
                    connection.Vault,
                    ResolveUploadsDirectory(),
                    cancellationToken);
                await connection.Vault.FlushAsync(FlushTimeout, cancellationToken);
                VaultStatus vaultStatus = await connection.Vault.GetStatusAsync(cancellationToken);
                if (vaultStatus.HealthyProviders == 0 || vaultStatus.PendingWrites > 0)
                {
                    throw new InvalidOperationException(
                        "No backup storage provider is available to receive the backup.");
                }

                succeeded = true;
            }
            finally
            {
                _backupGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            error = "Backup was cancelled.";
        }
        catch (Exception exception)
        {
            error = SanitizeError(exception.Message, settings);
            _logger.LogError("Backup creation failed: {Error}", error);
        }
        finally
        {
            lock (_sync)
            {
                _backupInProgress = false;
                _lastBackupAt = _timeProvider.GetUtcNow();
                _lastBackupSucceeded = succeeded;
                _lastBackupError = error;
                if (succeeded)
                {
                    _backedUpSequence = capturedSequence;
                }
            }
        }

        return succeeded;
    }

    private async Task BackupDatabaseAsync(IVault vault, CancellationToken cancellationToken)
    {
        string snapshotDirectory = Path.Combine(Path.GetTempPath(), "LinkStorage", "snapshots");
        Directory.CreateDirectory(snapshotDirectory);
        string snapshotPath = Path.Combine(snapshotDirectory, $"{Guid.NewGuid():N}.db");
        try
        {
            await SqliteDatabase.CreateSnapshotAsync(
                ResolveConnectionString(),
                snapshotPath,
                cancellationToken);
            await using var stream = new FileStream(
                snapshotPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous);
            await vault.WriteFileAsync(
                DatabaseVaultPath,
                stream,
                new WriteOptions(WritePolicy.Async),
                cancellationToken);
        }
        finally
        {
            TryDeleteFile(snapshotPath);
        }
    }

    private async Task<BackupStatus> RestoreInternalAsync(bool restart, CancellationToken cancellationToken)
    {
        BackupSettings settings = _settingsStore.Get();
        if (!BackupSettingsRules.IsEnabled(settings))
        {
            throw new BadRequestException("Backups are not configured.");
        }

        await _restoreGate.WaitAsync(cancellationToken);
        try
        {
            lock (_sync)
            {
                _restoreInProgress = true;
                _restartScheduled = false;
            }

            bool succeeded = false;
            bool restored = false;
            bool restartScheduled = false;
            string? error = null;
            try
            {
                await _backupGate.WaitAsync(cancellationToken);
                try
                {
                    await using IBackupVaultConnection connection =
                        await _vaultFactory.ConnectAsync(settings, cancellationToken);
                    await RestoreFromVaultAsync(connection.Vault, cancellationToken);
                }
                finally
                {
                    _backupGate.Release();
                }

                restored = true;
                if (restart)
                {
                    try
                    {
                        _restartLauncher.Launch();
                        restartScheduled = true;
                    }
                    catch (Exception exception)
                    {
                        succeeded = true;
                        error = "The backup was restored, but the application could not be restarted.";
                        _logger.LogError(
                            "The backup was restored, but scheduling the application restart failed: {Error}",
                            SanitizeError(exception.Message, settings));
                        throw new InvalidOperationException(error, exception);
                    }
                }

                succeeded = true;
            }
            catch (OperationCanceledException)
            {
                error = "Restore was cancelled.";
                throw;
            }
            catch (Exception exception)
            {
                if (restored && succeeded)
                {
                    throw;
                }

                string message = exception is BadRequestException
                    ? exception.Message
                    : $"Restore failed: {SanitizeError(exception.Message, settings)}";
                error = message;
                _logger.LogError("Restoring from backup failed: {Error}", message);
                throw new InvalidOperationException(message, exception);
            }
            finally
            {
                lock (_sync)
                {
                    _restoreInProgress = false;
                    _restartScheduled = restartScheduled;
                    _lastRestoreAt = _timeProvider.GetUtcNow();
                    _lastRestoreSucceeded = succeeded;
                    _lastRestoreError = error;
                }
            }

            return GetStatus();
        }
        finally
        {
            _restoreGate.Release();
        }
    }

    private async Task RestoreFromVaultAsync(IVault vault, CancellationToken cancellationToken)
    {
        string connectionString = ResolveConnectionString();
        string databasePath = SqliteDatabase.ResolveDatabasePath(connectionString);
        if (databasePath.Length == 0)
        {
            throw new InvalidOperationException(
                "The configured database is not a file-backed SQLite database.");
        }

        string uploadsDirectory = ResolveUploadsDirectory();
        string token = Guid.NewGuid().ToString("N");
        string stagedDatabase = databasePath + ".restore-" + token;
        string stagedUploads = uploadsDirectory + ".restore-" + token;
        string? databaseDirectory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(databaseDirectory))
        {
            Directory.CreateDirectory(databaseDirectory);
        }

        string trimmedUploads = uploadsDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? uploadsParent = Path.GetDirectoryName(trimmedUploads);
        if (!string.IsNullOrEmpty(uploadsParent))
        {
            Directory.CreateDirectory(uploadsParent);
        }

        try
        {
            await vault.SyncAsync(cancellationToken);
            Stream source;
            try
            {
                source = await vault.OpenReadAsync(DatabaseVaultPath, cancellationToken);
            }
            catch (FileNotFoundException exception)
            {
                throw new InvalidOperationException("No database backup was found in the vault.", exception);
            }

            await using (source)
            {
                await using var destination = new FileStream(
                    stagedDatabase,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    FileOptions.Asynchronous);
                await source.CopyToAsync(destination, cancellationToken);
            }

            await ValidateDatabaseSnapshotAsync(stagedDatabase, cancellationToken);
            TryDeleteFile(stagedDatabase + "-wal");
            TryDeleteFile(stagedDatabase + "-shm");
            Directory.CreateDirectory(stagedUploads);
            await UploadsBackup.DownloadAsync(vault, stagedUploads, cancellationToken);
        }
        catch
        {
            TryDeleteFile(stagedDatabase);
            TryDeleteFile(stagedDatabase + "-wal");
            TryDeleteFile(stagedDatabase + "-shm");
            TryDeleteDirectory(stagedUploads);
            throw;
        }

        try
        {
            SqliteConnection.ClearAllPools();
            ApplyRestoreSwap(databasePath, stagedDatabase, uploadsDirectory, stagedUploads, token);
        }
        catch
        {
            TryDeleteFile(stagedDatabase);
            TryDeleteDirectory(stagedUploads);
            throw;
        }
    }

    private static async Task ValidateDatabaseSnapshotAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            await using var connection = new SqliteConnection(builder.ToString());
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'Links'";
            long count = (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (count == 0)
            {
                throw new InvalidDataException(
                    "The backup database snapshot is not a valid LinkStorage database.");
            }
        }
        catch (SqliteException exception)
        {
            throw new InvalidDataException(
                "The backup database snapshot is not a valid SQLite database.",
                exception);
        }
    }

    internal static void ApplyRestoreSwap(
        string databasePath,
        string stagedDatabase,
        string uploadsDirectory,
        string stagedUploads,
        string token)
    {
        var movedOldFiles = new List<(string Original, string Backup)>();
        var movedNewFiles = new List<(string Source, string Target)>();
        var movedOldDirectories = new List<(string Original, string Backup)>();
        var movedNewDirectories = new List<(string Source, string Target)>();
        try
        {
            foreach (string suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                string original = databasePath + suffix;
                if (!File.Exists(original))
                {
                    continue;
                }

                string backup = original + ".restore-old-" + token;
                File.Move(original, backup);
                movedOldFiles.Add((original, backup));
            }

            File.Move(stagedDatabase, databasePath);
            movedNewFiles.Add((stagedDatabase, databasePath));

            if (Directory.Exists(uploadsDirectory))
            {
                string backupDirectory = uploadsDirectory + ".restore-old-" + token;
                Directory.Move(uploadsDirectory, backupDirectory);
                movedOldDirectories.Add((uploadsDirectory, backupDirectory));
            }

            if (Directory.Exists(stagedUploads))
            {
                Directory.Move(stagedUploads, uploadsDirectory);
                movedNewDirectories.Add((stagedUploads, uploadsDirectory));
            }
            else
            {
                Directory.CreateDirectory(uploadsDirectory);
            }

            foreach (var (_, backup) in movedOldFiles)
            {
                TryDeleteFile(backup);
            }

            foreach (var (_, backup) in movedOldDirectories)
            {
                TryDeleteDirectory(backup);
            }
        }
        catch
        {
            for (int index = movedNewDirectories.Count - 1; index >= 0; index--)
            {
                var (source, target) = movedNewDirectories[index];
                if (Directory.Exists(target))
                {
                    TryMoveDirectory(target, source);
                }
            }

            for (int index = movedNewFiles.Count - 1; index >= 0; index--)
            {
                var (source, target) = movedNewFiles[index];
                if (File.Exists(target))
                {
                    TryMoveFile(target, source);
                }
            }

            for (int index = movedOldDirectories.Count - 1; index >= 0; index--)
            {
                var (original, backup) = movedOldDirectories[index];
                if (Directory.Exists(backup))
                {
                    TryMoveDirectory(backup, original);
                }
            }

            for (int index = movedOldFiles.Count - 1; index >= 0; index--)
            {
                var (original, backup) = movedOldFiles[index];
                if (File.Exists(backup))
                {
                    TryMoveFile(backup, original);
                }
            }

            throw;
        }
    }

    private static string SanitizeError(string? message, BackupSettings settings)
    {
        string sanitized = (message ?? string.Empty)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
        foreach (string secret in EnumerateSecrets(settings))
        {
            if (secret.Length < 4)
            {
                continue;
            }

            sanitized = sanitized.Replace(secret, BackupSettings.SecretMask, StringComparison.Ordinal);
        }

        const int maxLength = 500;
        return sanitized.Length <= maxLength
            ? sanitized
            : sanitized[..maxLength] + "...";
    }

    private static IEnumerable<string> EnumerateSecrets(BackupSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.EncryptionKey))
        {
            yield return settings.EncryptionKey.Trim();
        }

        if (!string.IsNullOrWhiteSpace(settings.EncryptionPassphrase))
        {
            yield return settings.EncryptionPassphrase.Trim();
        }

        if (!string.IsNullOrWhiteSpace(settings.EncryptionSalt))
        {
            yield return settings.EncryptionSalt.Trim();
        }

        foreach (BackupProviderSettings provider in settings.Providers)
        {
            if (!string.IsNullOrWhiteSpace(provider.Token))
            {
                yield return provider.Token.Trim();
            }

            string variable = SettingsCredentialStore.EnvironmentVariableName(
                BackupProviderCatalog.NormalizeId(provider.Id));
            string? environmentToken = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(environmentToken))
            {
                yield return environmentToken.Trim();
            }
        }
    }

    private string ResolveConnectionString() =>
        _configuration.GetConnectionString("Default") ?? "Data Source=linkstorage.db";

    private string ResolveUploadsDirectory() =>
        Path.GetFullPath(_uploadOptions.Directory, _environment.ContentRootPath);

    private static void TryMoveFile(string source, string destination)
    {
        try
        {
            string? directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Move(source, destination, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryMoveDirectory(string source, string destination)
    {
        try
        {
            Directory.Move(source, destination);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
