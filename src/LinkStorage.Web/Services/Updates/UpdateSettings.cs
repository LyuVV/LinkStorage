namespace LinkStorage.Web.Services.Updates;

public static class UpdateCheckModes
{
    public const string Manual = "manual";
    public const string Startup = "startup";
    public const string Interval = "interval";

    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return normalized is Manual or Startup or Interval;
    }
}

public sealed record UpdateSettings
{
    public const int DefaultIntervalMinutes = 60;
    public const int MinIntervalMinutes = 1;
    public const int MaxIntervalMinutes = 10080;

    public string CheckMode { get; init; } = UpdateCheckModes.Startup;
    public int CheckIntervalMinutes { get; init; } = DefaultIntervalMinutes;
    public bool NotificationsEnabled { get; init; }
    public string DownloadFolder { get; init; } = string.Empty;
}

public sealed record UpdateSettingsInput(
    string? CheckMode,
    int? CheckIntervalMinutes,
    bool? NotificationsEnabled,
    string? DownloadFolder);
