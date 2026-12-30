namespace LinkStorage.Web.Services.Backup;

public sealed record BackupProviderStatus(
    string Id,
    bool Enabled,
    string Root,
    string Token,
    Dictionary<string, string> Settings);

public sealed record BackupSettingsStatus(
    int Copies,
    int ThrottleIntervalMinutes,
    string VaultId,
    string StatePath,
    string PendingWritesPath,
    string StagingPath,
    string EncryptionKey,
    string EncryptionPassphrase,
    string EncryptionSalt,
    bool Enabled,
    IReadOnlyList<BackupProviderStatus> Providers);

public sealed record BackupStatus(
    bool Enabled,
    string SettingsFilePath,
    BackupSettingsStatus Settings,
    bool BackupInProgress,
    bool PendingChanges,
    DateTimeOffset? LastBackupAt,
    bool? LastBackupSucceeded,
    string? LastBackupError,
    bool RestoreInProgress,
    bool RestartScheduled,
    DateTimeOffset? LastRestoreAt,
    bool? LastRestoreSucceeded,
    string? LastRestoreError);
