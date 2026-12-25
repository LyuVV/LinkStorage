namespace LinkStorage.Web.Services.Updates;

public sealed record UpdateSettingsStatus(
    string CheckMode,
    int CheckIntervalMinutes,
    bool NotificationsEnabled,
    string DownloadFolder,
    string DefaultDownloadFolder);

public sealed record UpdateCheckStatus(
    bool InProgress,
    bool? Succeeded,
    string? Message,
    bool UpdateAvailable,
    DateTimeOffset? LastCheckedAt);

public sealed record UpdateReleaseStatus(
    string Version,
    string TagName,
    string? Name,
    string? Notes,
    string? HtmlUrl,
    DateTimeOffset? PublishedAt,
    string? AssetName,
    long AssetSize);

public sealed record UpdateDownloadStatus(
    bool InProgress,
    double Progress,
    bool? Succeeded,
    string? FilePath,
    string? Version,
    string? Error);

public sealed record UpdateInstallStatus(
    bool InProgress,
    bool Scheduled,
    string? Message,
    string? Error);

public sealed record UpdateStatus(
    string CurrentVersion,
    UpdateSettingsStatus Settings,
    UpdateCheckStatus Check,
    UpdateReleaseStatus? Release,
    UpdateDownloadStatus Download,
    UpdateInstallStatus Install);
