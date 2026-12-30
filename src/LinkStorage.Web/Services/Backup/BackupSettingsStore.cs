using System.Text.Json;
using LinkStorage.Web.Options;
using Microsoft.Extensions.Options;

namespace LinkStorage.Web.Services.Backup;

public sealed class BackupSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly object _sync = new();
    private readonly string _filePath;
    private readonly string _contentRootPath;
    private readonly UploadOptions _uploadOptions;
    private BackupSettings? _current;

    public BackupSettingsStore(
        IWebHostEnvironment environment,
        IConfiguration configuration,
        IOptions<UploadOptions> uploadOptions)
    {
        _contentRootPath = environment.ContentRootPath;
        _uploadOptions = uploadOptions.Value;
        string? configured = configuration["Backup:SettingsFilePath"];
        _filePath = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(_contentRootPath, "backup-settings.json")
            : Path.GetFullPath(configured, _contentRootPath);
    }

    public string FilePath => _filePath;

    public BackupSettings Get()
    {
        lock (_sync)
        {
            _current ??= LoadLocked();
            return _current;
        }
    }

    public BackupSettings Save(BackupSettingsInput input)
    {
        BackupSettings current = Get();
        BackupSettings settings = ValidateAndMerge(input, current);

        lock (_sync)
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporaryPath, _filePath, overwrite: true);
            _current = settings;
        }

        return settings;
    }

    public static BackupSettingsStatus ToStatus(BackupSettings settings) => new(
        settings.Copies,
        settings.ThrottleIntervalMinutes,
        settings.VaultId,
        settings.StatePath,
        settings.PendingWritesPath,
        settings.StagingPath,
        Mask(settings.EncryptionKey),
        Mask(settings.EncryptionPassphrase),
        Mask(settings.EncryptionSalt),
        BackupSettingsRules.IsEnabled(settings),
        settings.Providers
            .Select(provider => new BackupProviderStatus(
                provider.Id,
                provider.Enabled,
                provider.Root,
                Mask(provider.Token),
                new Dictionary<string, string>(provider.Settings, StringComparer.OrdinalIgnoreCase)))
            .ToArray());

    private BackupSettings ValidateAndMerge(BackupSettingsInput input, BackupSettings current)
    {
        int copies = input.Copies ?? current.Copies;
        if (copies < 0 || copies > BackupSettings.MaxCopies)
        {
            throw new BadRequestException(
                $"copies must be between 0 and {BackupSettings.MaxCopies}.");
        }

        int throttle = input.ThrottleIntervalMinutes ?? current.ThrottleIntervalMinutes;
        if (throttle < BackupSettings.MinThrottleIntervalMinutes || throttle > BackupSettings.MaxThrottleIntervalMinutes)
        {
            throw new BadRequestException(
                $"throttleIntervalMinutes must be between {BackupSettings.MinThrottleIntervalMinutes} and {BackupSettings.MaxThrottleIntervalMinutes}.");
        }

        string vaultId = TrimOrDefault(input.VaultId, current.VaultId);
        string statePath = NormalizePath(input.StatePath, current.StatePath, "statePath");
        string pendingWritesPath = NormalizePath(input.PendingWritesPath, current.PendingWritesPath, "pendingWritesPath");
        string stagingPath = NormalizePath(input.StagingPath, current.StagingPath, "stagingPath");

        string encryptionKey = MergeSecret(current.EncryptionKey, input.EncryptionKey, "encryptionKey");
        string encryptionPassphrase = MergeSecret(current.EncryptionPassphrase, input.EncryptionPassphrase, "encryptionPassphrase");
        string encryptionSalt = MergeSecret(current.EncryptionSalt, input.EncryptionSalt, "encryptionSalt");

        if (encryptionKey.Length > 0)
        {
            try
            {
                if (Convert.FromBase64String(encryptionKey).Length != 32)
                {
                    throw new FormatException();
                }
            }
            catch (FormatException)
            {
                throw new BadRequestException("encryptionKey must be a base64-encoded 32-byte key.");
            }
        }

        if (encryptionSalt.Length > 0)
        {
            try
            {
                _ = Convert.FromBase64String(encryptionSalt);
            }
            catch (FormatException)
            {
                throw new BadRequestException("encryptionSalt must be base64-encoded random bytes.");
            }
        }

        List<BackupProviderSettings> providers = MergeProviders(input.Providers, current.Providers);
        bool enabled = copies > 0;
        if (enabled)
        {
            if (vaultId.Length == 0)
            {
                throw new BadRequestException("vaultId is required when backups are enabled.");
            }

            if (statePath.Length == 0 || pendingWritesPath.Length == 0 || stagingPath.Length == 0)
            {
                throw new BadRequestException("Backup state, pending writes and staging paths are required when backups are enabled.");
            }

            int enabledProviders = providers.Count(provider => provider.Enabled);
            if (enabledProviders == 0)
            {
                throw new BadRequestException("At least one backup provider must be enabled when copies is greater than 0.");
            }

            if (copies > enabledProviders)
            {
                throw new BadRequestException("copies cannot exceed the number of enabled backup providers.");
            }

            bool hasKey = encryptionKey.Length > 0;
            bool hasPassphrase = encryptionPassphrase.Length > 0 && encryptionSalt.Length > 0;
            if (!hasKey && !hasPassphrase)
            {
                throw new BadRequestException(
                    "Configure encryptionKey or encryptionPassphrase with encryptionSalt when backups are enabled.");
            }

            foreach (BackupProviderSettings provider in providers.Where(provider => provider.Enabled))
            {
                if (provider.Id == BackupProviderCatalog.GitHub &&
                    (string.IsNullOrWhiteSpace(GetSetting(provider.Settings, "Owner")) ||
                     string.IsNullOrWhiteSpace(GetSetting(provider.Settings, "Repo"))))
                {
                    throw new BadRequestException("The github provider requires settings Owner and Repo when enabled.");
                }

                if (provider.Id == BackupProviderCatalog.LocalFileSystem)
                {
                    ValidateLocalProviderRoot(provider.Root);
                }
            }
        }

        return new BackupSettings
        {
            Copies = copies,
            ThrottleIntervalMinutes = throttle,
            VaultId = vaultId,
            StatePath = statePath,
            PendingWritesPath = pendingWritesPath,
            StagingPath = stagingPath,
            EncryptionKey = encryptionKey,
            EncryptionPassphrase = encryptionPassphrase,
            EncryptionSalt = encryptionSalt,
            Providers = providers
        };
    }

    private static List<BackupProviderSettings> MergeProviders(
        IReadOnlyList<BackupProviderInput>? inputs,
        List<BackupProviderSettings> current)
    {
        Dictionary<string, BackupProviderInput> inputById = new(StringComparer.OrdinalIgnoreCase);
        if (inputs is not null)
        {
            foreach (BackupProviderInput? input in inputs)
            {
                if (input is null)
                {
                    throw new BadRequestException("Invalid backup provider entry.");
                }

                string id = BackupProviderCatalog.NormalizeId(input.Id);
                if (!BackupProviderCatalog.IsKnown(id))
                {
                    throw new BadRequestException($"Unknown backup provider '{id}'.");
                }

                if (!inputById.TryAdd(id, input))
                {
                    throw new BadRequestException($"Duplicate backup provider '{id}'.");
                }
            }
        }

        var defaults = BackupProviderCatalog.CreateDefaults().ToDictionary(
            provider => provider.Id,
            StringComparer.OrdinalIgnoreCase);
        var currentById = current
            .Where(provider => BackupProviderCatalog.IsKnown(provider.Id))
            .GroupBy(provider => BackupProviderCatalog.NormalizeId(provider.Id), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var result = new List<BackupProviderSettings>();
        foreach (string id in BackupProviderCatalog.Ids)
        {
            currentById.TryGetValue(id, out BackupProviderSettings? existing);
            defaults.TryGetValue(id, out BackupProviderSettings? fallback);
            inputById.TryGetValue(id, out BackupProviderInput? input);

            string token = MergeSecret(existing?.Token ?? string.Empty, input?.Token, $"{id} token");
            bool providerEnabled = input?.Enabled ?? existing?.Enabled ?? false;
            string root = TrimOrDefault(input?.Root, existing?.Root ?? fallback?.Root ?? string.Empty);

            Dictionary<string, string> settings = new(StringComparer.OrdinalIgnoreCase);
            if (existing?.Settings is not null)
            {
                foreach (var pair in existing.Settings)
                {
                    settings[pair.Key] = pair.Value;
                }
            }
            else if (fallback?.Settings is not null)
            {
                foreach (var pair in fallback.Settings)
                {
                    settings[pair.Key] = pair.Value;
                }
            }

            if (input?.Settings is not null)
            {
                settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in input.Settings)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                    {
                        continue;
                    }

                    settings[pair.Key.Trim()] = (pair.Value ?? string.Empty).Trim();
                }
            }

            result.Add(new BackupProviderSettings
            {
                Id = id,
                Enabled = providerEnabled,
                Root = root.Trim(),
                Token = token,
                Settings = settings
            });
        }

        return result;
    }

    private BackupSettings LoadLocked()
    {
        if (!File.Exists(_filePath))
        {
            return new BackupSettings();
        }

        try
        {
            BackupSettings? stored = JsonSerializer.Deserialize<BackupSettings>(
                File.ReadAllText(_filePath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (stored is null)
            {
                return new BackupSettings();
            }

            return NormalizeLoaded(stored);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return new BackupSettings();
        }
    }

    private BackupSettings NormalizeLoaded(BackupSettings stored)
    {
        var fallback = new BackupSettings();
        Dictionary<string, BackupProviderSettings> storedProviders = new(StringComparer.OrdinalIgnoreCase);
        if (stored.Providers is not null)
        {
            foreach (BackupProviderSettings? provider in stored.Providers)
            {
                if (provider is null)
                {
                    continue;
                }

                string id = BackupProviderCatalog.NormalizeId(provider.Id);
                if (BackupProviderCatalog.IsKnown(id))
                {
                    storedProviders[id] = provider;
                }
            }
        }

        var providers = new List<BackupProviderSettings>();
        foreach (var defaultProvider in BackupProviderCatalog.CreateDefaults())
        {
            if (!storedProviders.TryGetValue(defaultProvider.Id, out BackupProviderSettings? provider))
            {
                providers.Add(defaultProvider);
                continue;
            }

            Dictionary<string, string> settings = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in provider.Settings ?? [])
            {
                settings[pair.Key] = pair.Value ?? string.Empty;
            }

            providers.Add(new BackupProviderSettings
            {
                Id = defaultProvider.Id,
                Enabled = provider.Enabled,
                Root = (provider.Root ?? string.Empty).Trim(),
                Token = (provider.Token ?? string.Empty).Trim(),
                Settings = settings
            });
        }

        return new BackupSettings
        {
            Copies = Math.Clamp(stored.Copies, 0, BackupSettings.MaxCopies),
            ThrottleIntervalMinutes = Math.Clamp(
                stored.ThrottleIntervalMinutes,
                BackupSettings.MinThrottleIntervalMinutes,
                BackupSettings.MaxThrottleIntervalMinutes),
            VaultId = TrimOrDefault(stored.VaultId, fallback.VaultId),
            StatePath = TrimOrDefault(stored.StatePath, fallback.StatePath),
            PendingWritesPath = TrimOrDefault(stored.PendingWritesPath, fallback.PendingWritesPath),
            StagingPath = TrimOrDefault(stored.StagingPath, fallback.StagingPath),
            EncryptionKey = (stored.EncryptionKey ?? string.Empty).Trim(),
            EncryptionPassphrase = (stored.EncryptionPassphrase ?? string.Empty).Trim(),
            EncryptionSalt = (stored.EncryptionSalt ?? string.Empty).Trim(),
            Providers = providers
        };
    }

    private void ValidateLocalProviderRoot(string? root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new BadRequestException("The local provider requires a root folder when enabled.");
        }

        string fullPath = ResolveFullPathOrThrow(root.Trim(), "The local provider root is not a valid path.");
        string? pathRoot = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(pathRoot) &&
            string.Equals(
                fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                pathRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("The local provider root must be a folder, not a drive root.");
        }

        string contentRoot = Path.GetFullPath(_contentRootPath);
        if (IsSameOrAncestor(fullPath, contentRoot))
        {
            throw new BadRequestException(
                "The local provider root must be a dedicated folder and cannot be the application directory or one of its parent folders.");
        }

        string uploadsPath = Path.GetFullPath(_uploadOptions.Directory, contentRoot);
        if (IsSameOrAncestor(fullPath, uploadsPath) || IsSameOrAncestor(uploadsPath, fullPath))
        {
            throw new BadRequestException(
                "The local provider root cannot overlap the uploads directory.");
        }
    }

    private static bool IsSameOrAncestor(string candidate, string target)
    {
        string normalizedCandidate = NormalizeForComparison(candidate);
        string normalizedTarget = NormalizeForComparison(target);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (string.Equals(normalizedCandidate, normalizedTarget, comparison))
        {
            return true;
        }

        string prefix = normalizedCandidate.EndsWith(Path.DirectorySeparatorChar)
            ? normalizedCandidate
            : normalizedCandidate + Path.DirectorySeparatorChar;
        return normalizedTarget.StartsWith(prefix, comparison);
    }

    private static string NormalizeForComparison(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private string NormalizePath(string? input, string current, string name)
    {
        string value = TrimOrDefault(input, current);
        if (value.Length == 0)
        {
            return string.Empty;
        }

        _ = ResolveFullPathOrThrow(value, $"{name} is not a valid path.");
        return value;
    }

    private string ResolveFullPathOrThrow(string value, string errorMessage)
    {
        try
        {
            return Path.GetFullPath(value, _contentRootPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new BadRequestException(errorMessage);
        }
    }

    private static string MergeSecret(string? existing, string? input, string name)
    {
        if (input is null || string.Equals(input, BackupSettings.SecretMask, StringComparison.Ordinal))
        {
            return (existing ?? string.Empty).Trim();
        }

        string value = input.Trim();
        if (value.Contains('\0'))
        {
            throw new BadRequestException($"{name} is not valid.");
        }

        return value;
    }

    private static string TrimOrDefault(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback.Trim() : value.Trim();

    private static string GetSetting(Dictionary<string, string> settings, string name) =>
        settings.TryGetValue(name, out string? value) ? value : string.Empty;

    private static string Mask(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : BackupSettings.SecretMask;
}
