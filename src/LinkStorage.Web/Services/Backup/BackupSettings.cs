namespace LinkStorage.Web.Services.Backup;

public static class BackupProviderCatalog
{
    public const string GitHub = "github";
    public const string Yandex = "yandex";
    public const string LocalFileSystem = "local";

    public static IReadOnlyList<string> Ids { get; } = [GitHub, Yandex, LocalFileSystem];

    public static string NormalizeId(string? id) => (id ?? string.Empty).Trim().ToLowerInvariant();

    public static bool IsKnown(string? id)
    {
        string normalized = NormalizeId(id);
        return Ids.Contains(normalized, StringComparer.Ordinal);
    }

    public static List<BackupProviderSettings> CreateDefaults() =>
    [
        new BackupProviderSettings
        {
            Id = GitHub,
            Enabled = false,
            Root = "linkstorage",
            Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Owner"] = string.Empty,
                ["Repo"] = string.Empty,
                ["Branch"] = "main"
            }
        },
        new BackupProviderSettings
        {
            Id = Yandex,
            Enabled = false,
            Root = "/LinkStorage",
            Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        },
        new BackupProviderSettings
        {
            Id = LocalFileSystem,
            Enabled = false,
            Root = ".vault/local",
            Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        }
    ];
}

public sealed record BackupProviderSettings
{
    public string Id { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public string Root { get; init; } = string.Empty;
    public string Token { get; init; } = string.Empty;
    public Dictionary<string, string> Settings { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record BackupSettings
{
    public const int DefaultThrottleIntervalMinutes = 10;
    public const int MinThrottleIntervalMinutes = 1;
    public const int MaxThrottleIntervalMinutes = 10080;
    public const int MaxCopies = 10;
    public const string DefaultVaultId = "linkstorage";
    public const string DefaultStatePath = ".vault/state.json";
    public const string DefaultPendingWritesPath = ".vault/pending.json";
    public const string DefaultStagingPath = ".vault/staging";
    public const string SecretMask = "********";

    public int Copies { get; init; }
    public int ThrottleIntervalMinutes { get; init; } = DefaultThrottleIntervalMinutes;
    public string VaultId { get; init; } = DefaultVaultId;
    public string StatePath { get; init; } = DefaultStatePath;
    public string PendingWritesPath { get; init; } = DefaultPendingWritesPath;
    public string StagingPath { get; init; } = DefaultStagingPath;
    public string EncryptionKey { get; init; } = string.Empty;
    public string EncryptionPassphrase { get; init; } = string.Empty;
    public string EncryptionSalt { get; init; } = string.Empty;
    public List<BackupProviderSettings> Providers { get; init; } = BackupProviderCatalog.CreateDefaults();
}

public static class BackupSettingsRules
{
    public static bool HasEncryption(BackupSettings settings) =>
        !string.IsNullOrWhiteSpace(settings.EncryptionKey) ||
        (!string.IsNullOrWhiteSpace(settings.EncryptionPassphrase) &&
         !string.IsNullOrWhiteSpace(settings.EncryptionSalt));

    public static bool IsEnabled(BackupSettings settings) =>
        settings.Copies > 0 &&
        settings.Providers.Any(provider => provider.Enabled) &&
        !string.IsNullOrWhiteSpace(settings.VaultId) &&
        !string.IsNullOrWhiteSpace(settings.StatePath) &&
        !string.IsNullOrWhiteSpace(settings.PendingWritesPath) &&
        !string.IsNullOrWhiteSpace(settings.StagingPath) &&
        HasEncryption(settings);
}

public sealed record BackupProviderInput(
    string? Id,
    bool? Enabled,
    string? Root,
    string? Token,
    Dictionary<string, string>? Settings);

public sealed record BackupSettingsInput(
    int? Copies,
    int? ThrottleIntervalMinutes,
    string? VaultId,
    string? StatePath,
    string? PendingWritesPath,
    string? StagingPath,
    string? EncryptionKey,
    string? EncryptionPassphrase,
    string? EncryptionSalt,
    IReadOnlyList<BackupProviderInput>? Providers);
