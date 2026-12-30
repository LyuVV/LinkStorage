using System.Text.Json;
using LinkStorage.Web.Options;
using LinkStorage.Web.Services;
using LinkStorage.Web.Services.Backup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace LinkStorage.Tests;

public class BackupSettingsStoreTests
{
    [Fact]
    public void Get_ResolvesRelativePathAndFallsBackOnCorruptFile()
    {
        string directory = CreateDirectory();
        try
        {
            BackupSettingsStore store = CreateStore(directory);
            Assert.Equal(Path.Combine(directory, "backup-settings.json"), store.FilePath);
            Assert.Equal(0, store.Get().Copies);

            File.WriteAllText(store.FilePath, "{ not valid json");
            store = CreateStore(directory);
            BackupSettings settings = store.Get();
            Assert.Equal(0, settings.Copies);
            Assert.Equal(BackupSettings.DefaultThrottleIntervalMinutes, settings.ThrottleIntervalMinutes);
            Assert.Equal(3, settings.Providers.Count);
            Assert.False(BackupSettingsRules.IsEnabled(settings));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Get_NormalizesStoredSettingsAndMissingProviders()
    {
        string directory = CreateDirectory();
        try
        {
            BackupSettingsStore store = CreateStore(directory);
            var stored = new BackupSettings
            {
                Copies = 99,
                ThrottleIntervalMinutes = 0,
                VaultId = " ",
                StatePath = "",
                PendingWritesPath = " ",
                StagingPath = "",
                EncryptionKey = " key ",
                Providers =
                [
                    new BackupProviderSettings
                    {
                        Id = "yandex",
                        Enabled = true,
                        Root = null!,
                        Token = null!,
                        Settings = null!
                    },
                    new BackupProviderSettings { Id = "unknown", Enabled = true }
                ]
            };
            File.WriteAllText(store.FilePath, JsonSerializer.Serialize(stored));
            store = CreateStore(directory);

            BackupSettings loaded = store.Get();

            Assert.Equal(BackupSettings.MaxCopies, loaded.Copies);
            Assert.Equal(BackupSettings.MinThrottleIntervalMinutes, loaded.ThrottleIntervalMinutes);
            Assert.Equal(BackupSettings.DefaultVaultId, loaded.VaultId);
            Assert.Equal(BackupSettings.DefaultStatePath, loaded.StatePath);
            Assert.Equal(BackupSettings.DefaultPendingWritesPath, loaded.PendingWritesPath);
            Assert.Equal(BackupSettings.DefaultStagingPath, loaded.StagingPath);
            Assert.Equal("key", loaded.EncryptionKey);
            Assert.Equal(3, loaded.Providers.Count);
            BackupProviderSettings github = loaded.Providers.Single(provider => provider.Id == "github");
            Assert.False(github.Enabled);
            Assert.Equal("main", github.Settings["Branch"]);
            BackupProviderSettings yandex = loaded.Providers.Single(provider => provider.Id == "yandex");
            Assert.True(yandex.Enabled);
            Assert.Equal(string.Empty, yandex.Root);
            Assert.Equal(string.Empty, yandex.Token);
            Assert.Empty(yandex.Settings);
            BackupProviderSettings local = loaded.Providers.Single(provider => provider.Id == "local");
            Assert.False(local.Enabled);
            Assert.Equal(".vault/local", local.Root);
            Assert.Contains(loaded.Providers, provider => provider.Id == "github");
            Assert.DoesNotContain(loaded.Providers, provider => provider.Id == "unknown");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Save_MergesDefaultsAndWritesFile()
    {
        string directory = CreateDirectory();
        try
        {
            BackupSettingsStore store = CreateStore(directory);
            BackupSettings saved = store.Save(new BackupSettingsInput(
                Copies: 0,
                ThrottleIntervalMinutes: 5,
                VaultId: null,
                StatePath: null,
                PendingWritesPath: null,
                StagingPath: null,
                EncryptionKey: null,
                EncryptionPassphrase: null,
                EncryptionSalt: null,
                Providers:
                [
                    new BackupProviderInput("github", false, "custom-root", null, null)
                ]));

            Assert.True(File.Exists(store.FilePath));
            Assert.Equal(5, saved.ThrottleIntervalMinutes);
            Assert.Equal(BackupSettings.DefaultVaultId, saved.VaultId);
            BackupProviderSettings github = saved.Providers.Single(provider => provider.Id == "github");
            Assert.Equal("custom-root", github.Root);
            Assert.Equal("main", github.Settings["Branch"]);
            Assert.Contains("Owner", github.Settings.Keys);
            Assert.Equal(3, saved.Providers.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Rules_RequireCopiesEnabledProviderAndEncryption()
    {
        var providers = BackupProviderCatalog.CreateDefaults();
        BackupProviderSettings enabledGithub = providers[0] with
        {
            Enabled = true,
            Settings = new Dictionary<string, string> { ["Owner"] = "owner", ["Repo"] = "repo" }
        };
        BackupSettings baseline = new()
        {
            Providers = [enabledGithub, providers[1]]
        };

        Assert.False(BackupSettingsRules.IsEnabled(baseline));
        Assert.False(BackupSettingsRules.IsEnabled(baseline with { Copies = 1 }));
        Assert.True(BackupSettingsRules.IsEnabled(baseline with
        {
            Copies = 1,
            EncryptionKey = BackupTestContext.ValidKey
        }));
        Assert.True(BackupSettingsRules.IsEnabled(baseline with
        {
            Copies = 1,
            EncryptionPassphrase = "passphrase",
            EncryptionSalt = Convert.ToBase64String(new byte[16])
        }));
        Assert.False(BackupSettingsRules.IsEnabled(baseline with
        {
            Copies = 1,
            EncryptionPassphrase = "passphrase"
        }));
        Assert.Equal("github", BackupProviderCatalog.NormalizeId(" GitHub "));
        Assert.True(BackupProviderCatalog.IsKnown("yandex"));
        Assert.True(BackupProviderCatalog.IsKnown("local"));
        Assert.False(BackupProviderCatalog.IsKnown("dropbox"));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("wwwroot/uploads")]
    [InlineData("wwwroot/uploads/nested")]
    [InlineData("wwwroot")]
    public void Save_RejectsLocalRootOverlappingApplicationOrUploads(string root)
    {
        string directory = CreateDirectory();
        try
        {
            BackupSettingsStore store = CreateStore(directory);
            var input = new BackupSettingsInput(
                Copies: 1,
                ThrottleIntervalMinutes: null,
                VaultId: null,
                StatePath: null,
                PendingWritesPath: null,
                StagingPath: null,
                EncryptionKey: BackupTestContext.ValidKey,
                EncryptionPassphrase: null,
                EncryptionSalt: null,
                Providers:
                [
                    new BackupProviderInput("local", true, root, null, null)
                ]);

            var exception = Assert.Throws<BadRequestException>(() => store.Save(input));

            Assert.Contains("local provider root", exception.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Save_RejectsNullProviderEntry()
    {
        string directory = CreateDirectory();
        try
        {
            BackupSettingsStore store = CreateStore(directory);
            var input = new BackupSettingsInput(
                Copies: 0,
                ThrottleIntervalMinutes: null,
                VaultId: null,
                StatePath: null,
                PendingWritesPath: null,
                StagingPath: null,
                EncryptionKey: null,
                EncryptionPassphrase: null,
                EncryptionSalt: null,
                Providers: new BackupProviderInput[] { null! });

            var exception = Assert.Throws<BadRequestException>(() => store.Save(input));

            Assert.Contains("Invalid backup provider", exception.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static BackupSettingsStore CreateStore(string directory)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Backup:SettingsFilePath"] = "backup-settings.json"
            })
            .Build();
        var uploadOptions = Options.Create(new UploadOptions());
        return new BackupSettingsStore(new TestWebHostEnvironment(directory), configuration, uploadOptions);
    }

    private static string CreateDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"linkstorage-backup-store-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
