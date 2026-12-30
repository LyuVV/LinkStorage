using System.Text;
using DistributedVault.Core;
using DistributedVault.Engine;
using DistributedVault.Encryption;
using DistributedVault.Providers.GitHub;
using DistributedVault.Providers.LocalFileSystem;
using DistributedVault.Providers.Yandex;
using Microsoft.Extensions.DependencyInjection;

namespace LinkStorage.Web.Services.Backup;

public interface IBackupVaultConnection : IAsyncDisposable
{
    IVault Vault { get; }
}

public interface IBackupVaultFactory
{
    Task<IBackupVaultConnection> ConnectAsync(BackupSettings settings, CancellationToken cancellationToken = default);
}

public sealed class DistributedVaultConnectionFactory : IBackupVaultFactory
{
    private readonly IWebHostEnvironment _environment;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IReadOnlyDictionary<string, IStorageProvider> _providerOverrides;

    public DistributedVaultConnectionFactory(IWebHostEnvironment environment, ILoggerFactory loggerFactory)
        : this(environment, loggerFactory, null)
    {
    }

    public DistributedVaultConnectionFactory(
        IWebHostEnvironment environment,
        ILoggerFactory loggerFactory,
        IReadOnlyDictionary<string, IStorageProvider>? providerOverrides)
    {
        _environment = environment;
        _loggerFactory = loggerFactory;
        _providerOverrides = providerOverrides ??
            new Dictionary<string, IStorageProvider>(StringComparer.OrdinalIgnoreCase);
    }

    public Task<IBackupVaultConnection> ConnectAsync(
        BackupSettings settings,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!BackupSettingsRules.IsEnabled(settings))
        {
            throw new InvalidOperationException("Backups are not configured.");
        }

        string masterKey = BackupEncryption.ResolveMasterKey(settings);
        var services = new ServiceCollection();
        services.AddSingleton(_loggerFactory);
        services.AddLogging();
        services.AddSingleton<ICredentialStore>(new SettingsCredentialStore(settings));
        services.AddDistributedVault(options =>
        {
            options.VaultId = settings.VaultId;
            options.StatePath = ResolvePath(settings.StatePath);
            options.PendingWritesPath = ResolvePath(settings.PendingWritesPath);
            options.StagingPath = ResolvePath(settings.StagingPath);
            options.Copies = Math.Max(1, settings.Copies);
            options.WritePolicy = WritePolicy.Async;
            options.Providers = settings.Providers
                .Where(provider => provider.Enabled)
                .Select(provider =>
                {
                    string id = BackupProviderCatalog.NormalizeId(provider.Id);
                    string root = (provider.Root ?? string.Empty).Trim();
                    if (id == BackupProviderCatalog.LocalFileSystem)
                    {
                        if (root.Length == 0)
                        {
                            throw new InvalidOperationException("The local backup provider requires a root folder.");
                        }

                        root = ResolvePath(root);
                    }

                    return new ProviderDefinition
                    {
                        Id = id,
                        Root = root,
                        Settings = new Dictionary<string, string>(
                            provider.Settings ?? [],
                            StringComparer.OrdinalIgnoreCase)
                    };
                })
                .ToList();
        });
        services.Configure<EncryptionOptions>(options =>
        {
            options.KeyId = EncryptionOptions.DefaultKeyId;
            options.MasterKey = masterKey;
        });

        foreach (BackupProviderSettings provider in settings.Providers.Where(provider => provider.Enabled))
        {
            string id = BackupProviderCatalog.NormalizeId(provider.Id);
            if (_providerOverrides.TryGetValue(id, out IStorageProvider? overridden))
            {
                services.AddSingleton(overridden);
                continue;
            }

            switch (id)
            {
                case BackupProviderCatalog.GitHub:
                    services.AddDistributedVaultProvider<GitHubStorageProvider>();
                    break;
                case BackupProviderCatalog.Yandex:
                    services.AddDistributedVaultProvider<YandexDiskStorageProvider>();
                    break;
                case BackupProviderCatalog.LocalFileSystem:
                    services.AddDistributedVaultProvider<LocalFileSystemStorageProvider>();
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported backup provider '{id}'.");
            }
        }

        ServiceProvider serviceProvider = services.BuildServiceProvider();
        try
        {
            IVault vault = serviceProvider.GetRequiredService<IVault>();
            return Task.FromResult<IBackupVaultConnection>(new DistributedVaultConnection(serviceProvider, vault));
        }
        catch
        {
            serviceProvider.Dispose();
            throw;
        }
    }

    private string ResolvePath(string path) =>
        Path.GetFullPath(path, _environment.ContentRootPath);

    private sealed class DistributedVaultConnection(ServiceProvider serviceProvider, IVault vault)
        : IBackupVaultConnection
    {
        public IVault Vault { get; } = vault;

        public async ValueTask DisposeAsync()
        {
            try
            {
                await serviceProvider.DisposeAsync();
            }
            catch (Exception)
            {
            }
        }
    }
}

internal static class BackupEncryption
{
    private const int DefaultIterations = 600_000;
    private const int KeySize = 32;

    public static string ResolveMasterKey(BackupSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.EncryptionKey))
        {
            return settings.EncryptionKey.Trim();
        }

        if (!string.IsNullOrWhiteSpace(settings.EncryptionPassphrase) &&
            !string.IsNullOrWhiteSpace(settings.EncryptionSalt))
        {
            byte[] salt = Convert.FromBase64String(settings.EncryptionSalt.Trim());
            byte[] key = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
                settings.EncryptionPassphrase,
                salt,
                DefaultIterations,
                System.Security.Cryptography.HashAlgorithmName.SHA512,
                KeySize);
            return Convert.ToBase64String(key);
        }

        throw new InvalidOperationException("Backup encryption settings are incomplete.");
    }
}

internal sealed class SettingsCredentialStore : ICredentialStore
{
    private readonly Dictionary<string, string> _tokens = new(StringComparer.OrdinalIgnoreCase);

    public SettingsCredentialStore(BackupSettings settings)
    {
        foreach (BackupProviderSettings provider in settings.Providers.Where(provider => provider.Enabled))
        {
            if (string.IsNullOrWhiteSpace(provider.Token))
            {
                continue;
            }

            _tokens[EnvironmentVariableName(BackupProviderCatalog.NormalizeId(provider.Id))] = provider.Token.Trim();
        }
    }

    public ValueTask<string?> GetAsync(string name, CancellationToken cancellationToken = default)
    {
        if (_tokens.TryGetValue(name, out string? token) && !string.IsNullOrWhiteSpace(token))
        {
            return ValueTask.FromResult<string?>(token);
        }

        return ValueTask.FromResult(Environment.GetEnvironmentVariable(name));
    }

    internal static string EnvironmentVariableName(string providerId)
    {
        var builder = new StringBuilder("DV_PROVIDER_");
        foreach (char c in providerId)
        {
            builder.Append(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');
        }

        return builder.ToString() + "_TOKEN";
    }
}
