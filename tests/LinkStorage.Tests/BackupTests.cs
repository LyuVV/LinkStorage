using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LinkStorage.Web.Services.Backup;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LinkStorage.Tests;

public class BackupTests
{
    [Fact]
    public async Task GetBackupStatus_DefaultsToDisabled()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var status = await GetJsonAsync(client, "/api/backup");

        Assert.False(status.GetProperty("enabled").GetBoolean());
        Assert.Equal(factory.BackupSettingsPath, status.GetProperty("settingsFilePath").GetString());
        Assert.False(status.GetProperty("pendingChanges").GetBoolean());
        Assert.False(status.GetProperty("backupInProgress").GetBoolean());
        Assert.False(status.GetProperty("restoreInProgress").GetBoolean());
        Assert.False(status.GetProperty("restartScheduled").GetBoolean());
        var settings = status.GetProperty("settings");
        Assert.Equal(0, settings.GetProperty("copies").GetInt32());
        Assert.Equal(10, settings.GetProperty("throttleIntervalMinutes").GetInt32());
        Assert.Equal(string.Empty, settings.GetProperty("encryptionKey").GetString());
        Assert.False(settings.GetProperty("enabled").GetBoolean());
        var providers = settings.GetProperty("providers");
        Assert.Equal(3, providers.GetArrayLength());
        Assert.Equal("github", providers[0].GetProperty("id").GetString());
        Assert.False(providers[0].GetProperty("enabled").GetBoolean());
        Assert.Equal(string.Empty, providers[0].GetProperty("token").GetString());
        Assert.Equal("yandex", providers[1].GetProperty("id").GetString());
        Assert.Equal("local", providers[2].GetProperty("id").GetString());
        Assert.False(providers[2].GetProperty("enabled").GetBoolean());
        Assert.Equal(".vault/local", providers[2].GetProperty("root").GetString());
        Assert.False(File.Exists(factory.BackupSettingsPath));
    }

    [Fact]
    public async Task BackupSettings_PersistsValidatesAndMasksSecrets()
    {
        using var context = new BackupTestContext();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock))
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();

        var savedResponse = await client.PutAsJsonAsync(
            "/api/backup/settings",
            BackupTestContext.SettingsPayload(settings));
        Assert.True(savedResponse.IsSuccessStatusCode, await savedResponse.Content.ReadAsStringAsync());
        string savedBody = await savedResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("gh-token-secret", savedBody);
        Assert.DoesNotContain(settings.EncryptionKey, savedBody);

        var saved = JsonDocument.Parse(savedBody).RootElement.Clone();
        Assert.True(saved.GetProperty("enabled").GetBoolean());
        var savedSettings = saved.GetProperty("settings");
        Assert.Equal(1, savedSettings.GetProperty("copies").GetInt32());
        Assert.Equal(10, savedSettings.GetProperty("throttleIntervalMinutes").GetInt32());
        Assert.Equal(BackupSettings.SecretMask, savedSettings.GetProperty("encryptionKey").GetString());
        Assert.Equal(string.Empty, savedSettings.GetProperty("encryptionPassphrase").GetString());
        Assert.Equal(string.Empty, savedSettings.GetProperty("encryptionSalt").GetString());
        var github = savedSettings.GetProperty("providers")[0];
        Assert.True(github.GetProperty("enabled").GetBoolean());
        Assert.Equal(BackupSettings.SecretMask, github.GetProperty("token").GetString());
        Assert.Equal("test-owner", github.GetProperty("settings").GetProperty("Owner").GetString());

        string stored = await File.ReadAllTextAsync(factory.BackupSettingsPath);
        Assert.Contains("gh-token-secret", stored);
        Assert.Contains(settings.EncryptionKey, stored);

        var roundTripResponse = await client.PutAsJsonAsync("/api/backup/settings", new
        {
            throttleIntervalMinutes = 20,
            encryptionKey = BackupSettings.SecretMask,
            providers = new object[]
            {
                new
                {
                    id = "github",
                    enabled = true,
                    root = "vault",
                    token = BackupSettings.SecretMask,
                    settings = new Dictionary<string, string>
                    {
                        ["Owner"] = "test-owner",
                        ["Repo"] = "test-repo",
                        ["Branch"] = "main"
                    }
                }
            }
        });
        Assert.True(roundTripResponse.IsSuccessStatusCode, await roundTripResponse.Content.ReadAsStringAsync());
        var roundTrip = await GetJsonAsync(roundTripResponse);
        Assert.True(roundTrip.GetProperty("enabled").GetBoolean());
        Assert.Equal(20, roundTrip.GetProperty("settings").GetProperty("throttleIntervalMinutes").GetInt32());
        Assert.Equal(BackupSettings.SecretMask, roundTrip.GetProperty("settings").GetProperty("encryptionKey").GetString());
        Assert.Equal(BackupSettings.SecretMask, roundTrip.GetProperty("settings").GetProperty("providers")[0].GetProperty("token").GetString());
        stored = await File.ReadAllTextAsync(factory.BackupSettingsPath);
        Assert.Contains("gh-token-secret", stored);
        Assert.Contains(settings.EncryptionKey, stored);

        await AssertBadSettingsAsync(client, new { copies = -1 }, "copies");
        await AssertBadSettingsAsync(client, new { copies = BackupSettings.MaxCopies + 1 }, "copies");
        await AssertBadSettingsAsync(client, new { throttleIntervalMinutes = 0 }, "throttleIntervalMinutes");
        await AssertBadSettingsAsync(client, new { copies = 1, providers = new object[] { new { id = "github", enabled = false } } }, "provider");
        await AssertBadSettingsAsync(client, new
        {
            copies = 2,
            providers = new object[] { new { id = "github", enabled = true, settings = new Dictionary<string, string> { ["Owner"] = "o", ["Repo"] = "r" } } }
        }, "copies");
        await AssertBadSettingsAsync(client, new
        {
            copies = 1,
            providers = new object[] { new { id = "github", enabled = true, settings = new Dictionary<string, string> { ["Owner"] = "o" } } }
        }, "Owner");
        await AssertBadSettingsAsync(client, new { encryptionKey = "not-base64" }, "encryptionKey");
        await AssertBadSettingsAsync(client, new
        {
            encryptionKey = Convert.ToBase64String(new byte[4])
        }, "encryptionKey");
        await AssertBadSettingsAsync(client, new
        {
            encryptionKey = "",
            encryptionPassphrase = "passphrase",
            encryptionSalt = ""
        }, "encryption");
        await AssertBadSettingsAsync(client, new
        {
            encryptionSalt = "not-base64"
        }, "encryptionSalt");
        await AssertBadSettingsAsync(client, new
        {
            copies = 1,
            providers = new object[] { new { id = "local", enabled = true, root = "bad\0root" } }
        }, "local provider");
        await AssertBadSettingsAsync(client, new
        {
            copies = 1,
            providers = new object[] { new { id = "local", enabled = true, root = Path.GetPathRoot(Path.GetTempPath())! } }
        }, "drive root");
        await AssertBadSettingsAsync(client, new
        {
            providers = new object[] { new { id = "dropbox", enabled = false } }
        }, "Unknown backup provider");
        await AssertBadSettingsAsync(client, new
        {
            providers = new object[] { new { id = "github" }, new { id = "github" } }
        }, "Duplicate backup provider");
        await AssertBadSettingsAsync(client, new
        {
            providers = new object?[] { null }
        }, "Invalid backup provider");
        await AssertBadSettingsAsync(client, new
        {
            copies = 1,
            providers = new object[] { new { id = "local", enabled = true, root = "." } }
        }, "local provider root");
        await AssertBadSettingsAsync(client, new
        {
            copies = 1,
            providers = new object[] { new { id = "local", enabled = true, root = factory.UploadsPath } }
        }, "overlap the uploads directory");
        await AssertBadSettingsAsync(client, new
        {
            copies = 1,
            providers = new object[]
            {
                new { id = "local", enabled = true, root = Path.Combine(factory.UploadsPath, "nested") }
            }
        }, "overlap the uploads directory");
        await AssertBadSettingsAsync(client, new { statePath = "bad\0path" }, "statePath");

        var clearResponse = await client.PutAsJsonAsync("/api/backup/settings", new
        {
            copies = 0,
            encryptionKey = "",
            providers = new object[]
            {
                new
                {
                    id = "github",
                    enabled = false,
                    root = "vault",
                    token = "",
                    settings = new Dictionary<string, string>()
                }
            }
        });
        Assert.True(clearResponse.IsSuccessStatusCode, await clearResponse.Content.ReadAsStringAsync());
        var cleared = await GetJsonAsync(clearResponse);
        Assert.False(cleared.GetProperty("enabled").GetBoolean());
        Assert.Equal(string.Empty, cleared.GetProperty("settings").GetProperty("encryptionKey").GetString());
        Assert.Equal(string.Empty, cleared.GetProperty("settings").GetProperty("providers")[0].GetProperty("token").GetString());
        stored = await File.ReadAllTextAsync(factory.BackupSettingsPath);
        Assert.DoesNotContain("gh-token-secret", stored);
        Assert.DoesNotContain(settings.EncryptionKey, stored);
    }

    [Fact]
    public async Task Backup_IsThrottledAndIncludesPendingChangesInNextBackup()
    {
        using var context = new BackupTestContext();
        var delay = new ManualBackupDelay(context.Clock);
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(delay)
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings(throttleIntervalMinutes: 10);
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        await CreateTagAsync(client, "first");
        await WaitForIdleAsync(backups);
        var firstStatus = await GetJsonAsync(client, "/api/backup");
        Assert.True(firstStatus.GetProperty("lastBackupSucceeded").GetBoolean());
        DateTimeOffset firstBackupAt = firstStatus.GetProperty("lastBackupAt").GetDateTimeOffset();
        Assert.False(firstStatus.GetProperty("pendingChanges").GetBoolean());

        await CreateTagAsync(client, "second");
        TimeSpan requested = await delay.WaitForRequestAsync(0, TimeoutToken());
        Assert.Equal(TimeSpan.FromMinutes(10), requested);
        var throttledStatus = await GetJsonAsync(client, "/api/backup");
        Assert.True(throttledStatus.GetProperty("pendingChanges").GetBoolean());
        Assert.Equal(firstBackupAt, throttledStatus.GetProperty("lastBackupAt").GetDateTimeOffset());
        Assert.Equal(1, delay.RequestCount);

        await CreateTagAsync(client, "third");
        Assert.Equal(1, delay.RequestCount);
        Assert.True((await GetJsonAsync(client, "/api/backup")).GetProperty("pendingChanges").GetBoolean());

        delay.Complete(0);
        await WaitForIdleAsync(backups);
        var finalStatus = await GetJsonAsync(client, "/api/backup");
        Assert.False(finalStatus.GetProperty("pendingChanges").GetBoolean());
        Assert.Equal(firstBackupAt.AddMinutes(10), finalStatus.GetProperty("lastBackupAt").GetDateTimeOffset());
        Assert.Equal(1, delay.RequestCount);

        byte[] database = await ReadVaultDatabaseAsync(context, settings);
        HashSet<string> tags = ReadTags(database);
        Assert.Contains("first", tags);
        Assert.Contains("second", tags);
        Assert.Contains("third", tags);
    }

    [Fact]
    public async Task Backup_SyncsUploadsIncrementallyForAddChangeAndDelete()
    {
        using var context = new BackupTestContext();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock), recording: true)
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();
        RecordingVaultFactory recorder = Assert.IsType<RecordingVaultFactory>(context.Recorder);

        Directory.CreateDirectory(Path.Combine(factory.UploadsPath, "nested"));
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "keep.txt"), "keep");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "remove.txt"), "remove");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "nested", "change.png"), "old");

        await CreateTagAsync(client, "first");
        await WaitForIdleAsync(backups);

        var firstVault = await ReadVaultAsync(context, settings);
        Assert.Equal("keep", Encoding.UTF8.GetString(firstVault["wwwroot/uploads/keep.txt"]));
        Assert.Equal("remove", Encoding.UTF8.GetString(firstVault["wwwroot/uploads/remove.txt"]));
        Assert.Equal("old", Encoding.UTF8.GetString(firstVault["wwwroot/uploads/nested/change.png"]));
        Assert.Contains("wwwroot/uploads.manifest.json", firstVault.Keys);
        var firstWritten = recorder.Written.ToHashSet(StringComparer.Ordinal);
        Assert.Contains("linkstorage.db", firstWritten);
        Assert.Contains("wwwroot/uploads/keep.txt", firstWritten);
        Assert.Contains("wwwroot/uploads/remove.txt", firstWritten);
        Assert.Contains("wwwroot/uploads/nested/change.png", firstWritten);

        int writtenBefore = recorder.Written.Count;
        int deletedBefore = recorder.Deleted.Count;

        File.Delete(Path.Combine(factory.UploadsPath, "remove.txt"));
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "nested", "change.png"), "new");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "added.txt"), "added");

        backups.NotifyChanged();
        await WaitForIdleAsync(backups);

        string[] writtenDelta = recorder.Written.Skip(writtenBefore).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            [
                "linkstorage.db",
                "wwwroot/uploads.manifest.json",
                "wwwroot/uploads/added.txt",
                "wwwroot/uploads/nested/change.png"
            ],
            writtenDelta);
        string[] deletedDelta = recorder.Deleted.Skip(deletedBefore).ToArray();
        Assert.Equal(["wwwroot/uploads/remove.txt"], deletedDelta);

        var secondVault = await ReadVaultAsync(context, settings);
        Assert.Equal("keep", Encoding.UTF8.GetString(secondVault["wwwroot/uploads/keep.txt"]));
        Assert.Equal("new", Encoding.UTF8.GetString(secondVault["wwwroot/uploads/nested/change.png"]));
        Assert.Equal("added", Encoding.UTF8.GetString(secondVault["wwwroot/uploads/added.txt"]));
        Assert.DoesNotContain("wwwroot/uploads/remove.txt", secondVault.Keys);
        string manifestJson = Encoding.UTF8.GetString(secondVault["wwwroot/uploads.manifest.json"]);
        Assert.DoesNotContain("remove.txt", manifestJson);
        Assert.Contains("added.txt", manifestJson);
    }

    [Fact]
    public async Task PhotoUploadAndDelete_AreIncludedInBackups()
    {
        using var context = new BackupTestContext();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock))
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var link = await PostAsync(client, "/api/links", new
        {
            url = "https://example.com/photo-backup",
            title = "Photo backup",
            description = "Photo backup link",
            linkTypeId = type.GetProperty("id").GetInt32(),
            tagIds = Array.Empty<int>(),
            personIds = Array.Empty<int>(),
            topicIds = Array.Empty<int>()
        });
        int linkId = link.GetProperty("id").GetInt32();
        await WaitForIdleAsync(backups);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]), "image", "photo.png");
        var upload = await client.PostAsync($"/api/links/{linkId}/image", form);
        Assert.True(upload.IsSuccessStatusCode, await upload.Content.ReadAsStringAsync());
        await WaitForIdleAsync(backups);
        string? imagePath = (await GetJsonAsync(upload)).GetProperty("imagePath").GetString();
        Assert.NotNull(imagePath);
        string filename = imagePath!["/uploads/".Length..];

        var vaultWithPhoto = await ReadVaultAsync(context, settings);
        Assert.Contains($"wwwroot/uploads/{filename}", vaultWithPhoto.Keys);

        var delete = await client.DeleteAsync($"/api/links/{linkId}/image");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        await WaitForIdleAsync(backups);

        var vaultWithoutPhoto = await ReadVaultAsync(context, settings);
        Assert.DoesNotContain($"wwwroot/uploads/{filename}", vaultWithoutPhoto.Keys);
    }

    [Fact]
    public async Task ManualRestore_OverwritesLocalDataAndRestartsApp()
    {
        using var context = new BackupTestContext();
        var launcher = new FakeBackupRestartLauncher();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock), launcher)
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "keep.txt"), "backup");
        await CreateTagAsync(client, "backup-tag");
        await WaitForIdleAsync(backups);
        Assert.True((await GetJsonAsync(client, "/api/backup")).GetProperty("lastBackupSucceeded").GetBoolean());

        await SaveSettingsAsync(client, settings with { Copies = 0 });
        await CreateTagAsync(client, "local-only");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "keep.txt"), "local");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "local-only.txt"), "local");
        await SaveSettingsAsync(client, settings);

        var restore = await client.PostAsync("/api/backup/restore", content: null);
        Assert.True(restore.IsSuccessStatusCode, await restore.Content.ReadAsStringAsync());
        var status = await GetJsonAsync(restore);
        Assert.True(status.GetProperty("lastRestoreSucceeded").GetBoolean());
        Assert.True(status.GetProperty("restartScheduled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastRestoreError").ValueKind);
        Assert.Equal(1, launcher.LaunchCount);

        var tags = await GetJsonAsync(client, "/api/tags");
        string[] names = tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()!).ToArray();
        Assert.Contains("backup-tag", names);
        Assert.DoesNotContain("local-only", names);
        Assert.Equal("backup", await File.ReadAllTextAsync(Path.Combine(factory.UploadsPath, "keep.txt")));
        Assert.False(File.Exists(Path.Combine(factory.UploadsPath, "local-only.txt")));
    }

    [Fact]
    public async Task ManualRestore_FailureLeavesLocalDataIntact()
    {
        using var context = new BackupTestContext();
        var launcher = new FakeBackupRestartLauncher();
        var capture = new CapturingLoggerProvider();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock), launcher)(services);
                services.AddLogging(builder => builder.AddProvider(capture));
            }
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();

        await CreateTagAsync(client, "keep-local");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "local.txt"), "local");
        await SaveSettingsAsync(client, settings);

        var restore = await client.PostAsync("/api/backup/restore", content: null);
        Assert.Equal(HttpStatusCode.BadRequest, restore.StatusCode);
        string error = await restore.Content.ReadAsStringAsync();
        Assert.Contains("No database backup was found in the vault", error);

        var status = await GetJsonAsync(client, "/api/backup");
        Assert.False(status.GetProperty("lastRestoreSucceeded").GetBoolean());
        Assert.False(status.GetProperty("restartScheduled").GetBoolean());
        Assert.Contains("No database backup was found in the vault", status.GetProperty("lastRestoreError").GetString());
        Assert.Equal(0, launcher.LaunchCount);
        Assert.NotEmpty(capture.Messages);
        foreach (string message in capture.Messages)
        {
            Assert.DoesNotContain("gh-token-secret", message);
            Assert.DoesNotContain(settings.EncryptionKey, message);
        }

        var tags = await GetJsonAsync(client, "/api/tags");
        Assert.Contains(
            tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()),
            name => name == "keep-local");
        Assert.Equal("local", await File.ReadAllTextAsync(Path.Combine(factory.UploadsPath, "local.txt")));
        AssertNoRestoreLeftovers(factory);
    }

    [Fact]
    public async Task ManualRestore_RejectsCorruptedDatabaseSnapshotAndKeepsLocalData()
    {
        using var context = new BackupTestContext();
        var launcher = new FakeBackupRestartLauncher();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock), launcher)
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();

        await CreateTagAsync(client, "keep-local");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "local.txt"), "local");
        await BackupTestContext.SeedVaultAsync(
            settings,
            context.Harness,
            context.WorkingDirectory,
            Encoding.UTF8.GetBytes("not a sqlite database"),
            new Dictionary<string, byte[]> { ["vault.txt"] = [1] });
        await SaveSettingsAsync(client, settings);

        var restore = await client.PostAsync("/api/backup/restore", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, restore.StatusCode);
        Assert.Contains("not a valid", await restore.Content.ReadAsStringAsync());
        var status = await GetJsonAsync(client, "/api/backup");
        Assert.False(status.GetProperty("lastRestoreSucceeded").GetBoolean());
        Assert.False(status.GetProperty("restartScheduled").GetBoolean());
        Assert.Equal(0, launcher.LaunchCount);
        var tags = await GetJsonAsync(client, "/api/tags");
        Assert.Contains(
            tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()),
            name => name == "keep-local");
        Assert.Equal("local", await File.ReadAllTextAsync(Path.Combine(factory.UploadsPath, "local.txt")));
        Assert.False(File.Exists(Path.Combine(factory.UploadsPath, "vault.txt")));
        AssertNoRestoreLeftovers(factory);
    }

    [Fact]
    public async Task ManualRestore_ReportsRestartFailureDistinctlyAfterRestoringData()
    {
        using var context = new BackupTestContext();
        var launcher = new FakeBackupRestartLauncher
        {
            Failure = new InvalidOperationException("cannot start replacement process")
        };
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock), launcher)
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        await CreateTagAsync(client, "backup-tag");
        await WaitForIdleAsync(backups);
        Assert.True((await GetJsonAsync(client, "/api/backup")).GetProperty("lastBackupSucceeded").GetBoolean());

        await SaveSettingsAsync(client, settings with { Copies = 0 });
        await CreateTagAsync(client, "local-only");
        await SaveSettingsAsync(client, settings);

        var restore = await client.PostAsync("/api/backup/restore", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, restore.StatusCode);
        string error = await restore.Content.ReadAsStringAsync();
        Assert.Contains("backup was restored, but the application could not be restarted", error);
        Assert.DoesNotContain("Restore failed", error);
        Assert.Equal(1, launcher.LaunchCount);

        var tags = await GetJsonAsync(client, "/api/tags");
        string[] names = tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()!).ToArray();
        Assert.Contains("backup-tag", names);
        Assert.DoesNotContain("local-only", names);

        var status = await GetJsonAsync(client, "/api/backup");
        Assert.True(status.GetProperty("lastRestoreSucceeded").GetBoolean());
        Assert.False(status.GetProperty("restartScheduled").GetBoolean());
        Assert.Contains(
            "backup was restored, but the application could not be restarted",
            status.GetProperty("lastRestoreError").GetString());
        AssertNoRestoreLeftovers(factory);
    }

    [Fact]
    public async Task ApplyRestoreSwap_RollbackRestoresDatabaseWhenUploadsSwapFails()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"linkstorage-swap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string databasePath = Path.Combine(directory, "linkstorage.db");
            string stagedDatabase = databasePath + ".restore-token";
            string uploadsPath = Path.Combine(directory, "uploads");
            string stagedUploads = uploadsPath + ".restore-token";
            await File.WriteAllTextAsync(databasePath, "old-database");
            await File.WriteAllTextAsync(stagedDatabase, "new-database");
            await File.WriteAllTextAsync(uploadsPath, "obstacle-file");

            Assert.ThrowsAny<IOException>(() => BackupService.ApplyRestoreSwap(
                databasePath,
                stagedDatabase,
                uploadsPath,
                stagedUploads,
                "token"));

            Assert.Equal("old-database", await File.ReadAllTextAsync(databasePath));
            Assert.Equal("new-database", await File.ReadAllTextAsync(stagedDatabase));
            Assert.False(Directory.Exists(stagedUploads));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CredentialStore_FallsBackToEnvironmentVariable()
    {
        const string variableName = "DV_PROVIDER_TESTENV_TOKEN";
        string? previous = Environment.GetEnvironmentVariable(variableName);
        try
        {
            Environment.SetEnvironmentVariable(variableName, null);
            var empty = new SettingsCredentialStore(new BackupSettings
            {
                Providers =
                [
                    new BackupProviderSettings { Id = "testenv", Enabled = true }
                ]
            });
            Assert.Null(await empty.GetAsync(variableName));

            Environment.SetEnvironmentVariable(variableName, "environment-token");
            Assert.Equal("environment-token", await empty.GetAsync(variableName));

            var configured = new SettingsCredentialStore(new BackupSettings
            {
                Providers =
                [
                    new BackupProviderSettings { Id = "testenv", Enabled = true, Token = "settings-token" }
                ]
            });
            Assert.Equal("settings-token", await configured.GetAsync(variableName));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variableName, previous);
        }
    }

    [Fact]
    public async Task StartupRestore_RestoresDatabaseAndUploads_WhenLocalStorageIsEmpty()
    {
        byte[] uploadBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        byte[] databaseBytes = await CreateDatabaseSnapshotAsync("restored-tag");

        using var context = new BackupTestContext();
        BackupSettings settings = context.CreateSettings();
        await BackupTestContext.SeedVaultAsync(
            settings,
            context.Harness,
            context.WorkingDirectory,
            databaseBytes,
            new Dictionary<string, byte[]> { ["restored.png"] = uploadBytes });

        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock))
        };
        factory.WriteBackupSettings(settings);
        var client = factory.CreateClient();

        var tags = await GetJsonAsync(client, "/api/tags");
        Assert.Contains(
            tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()),
            name => name == "restored-tag");
        Assert.True(File.Exists(Path.Combine(factory.UploadsPath, "restored.png")));
        Assert.Equal(uploadBytes, await File.ReadAllBytesAsync(Path.Combine(factory.UploadsPath, "restored.png")));

        var status = await GetJsonAsync(client, "/api/backup");
        Assert.True(status.GetProperty("enabled").GetBoolean());
        Assert.True(status.GetProperty("lastRestoreSucceeded").GetBoolean());
        Assert.False(status.GetProperty("restartScheduled").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("lastRestoreAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastRestoreError").ValueKind);
    }

    [Fact]
    public async Task StartupRestore_RestoresIntoEmptyMigratedDatabase()
    {
        byte[] databaseBytes = await CreateDatabaseSnapshotAsync("schema-restored");
        using var context = new BackupTestContext();
        BackupSettings settings = context.CreateSettings();
        await BackupTestContext.SeedVaultAsync(
            settings,
            context.Harness,
            context.WorkingDirectory,
            databaseBytes,
            new Dictionary<string, byte[]> { ["schema.png"] = [1, 2, 3] });

        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock))
        };
        factory.WriteBackupSettings(settings);
        await using (var local = new SqliteConnection($"Data Source={factory.DatabasePath};Mode=ReadWriteCreate;Pooling=False"))
        {
            await local.OpenAsync();
            await using var command = local.CreateCommand();
            command.CommandText = """
                CREATE TABLE "__EFMigrationsHistory" (
                    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
                    "ProductVersion" TEXT NOT NULL
                );
                INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                VALUES ('20260101000000_Initial', '10.0.7');
                """;
            await command.ExecuteNonQueryAsync();
        }

        var client = factory.CreateClient();

        var tags = await GetJsonAsync(client, "/api/tags");
        Assert.Contains(
            tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()),
            name => name == "schema-restored");
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(factory.UploadsPath, "schema.png")));
        Assert.True((await GetJsonAsync(client, "/api/backup")).GetProperty("lastRestoreSucceeded").GetBoolean());
    }

    [Fact]
    public async Task StartupRestore_SkipsWhenLocalDatabaseHasData()
    {
        byte[] vaultDatabase = await CreateDatabaseSnapshotAsync("vault-tag");
        byte[] localDatabase = await CreateDatabaseSnapshotAsync("local-tag");
        using var context = new BackupTestContext();
        BackupSettings settings = context.CreateSettings();
        await BackupTestContext.SeedVaultAsync(
            settings,
            context.Harness,
            context.WorkingDirectory,
            vaultDatabase,
            new Dictionary<string, byte[]> { ["vault-only.txt"] = [1] });

        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock))
        };
        factory.WriteBackupSettings(settings);
        await File.WriteAllBytesAsync(factory.DatabasePath, localDatabase);
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "local.txt"), "local");

        var client = factory.CreateClient();

        var tags = await GetJsonAsync(client, "/api/tags");
        string[] names = tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()!).ToArray();
        Assert.Contains("local-tag", names);
        Assert.DoesNotContain("vault-tag", names);
        Assert.True(File.Exists(Path.Combine(factory.UploadsPath, "local.txt")));
        Assert.False(File.Exists(Path.Combine(factory.UploadsPath, "vault-only.txt")));
        var status = await GetJsonAsync(client, "/api/backup");
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastRestoreAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastRestoreSucceeded").ValueKind);
    }

    [Fact]
    public async Task Backup_FailureIsReportedAndRetriesAfterThrottleInterval()
    {
        using var context = new BackupTestContext();
        SwitchableVaultFactory? switchable = null;
        context.WrapFactory = inner =>
        {
            switchable = new SwitchableVaultFactory(inner);
            return switchable;
        };
        var delay = new ManualBackupDelay(context.Clock);
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(delay)
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings(throttleIntervalMinutes: 10);
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        switchable!.Fail = true;
        switchable.Message = $"vault unavailable for token {settings.Providers[0].Token}";
        await CreateTagAsync(client, "failed");
        TimeSpan retryDelay = await delay.WaitForRequestAsync(0, TimeoutToken());
        Assert.Equal(TimeSpan.FromMinutes(10), retryDelay);

        var failedStatus = await GetJsonAsync(client, "/api/backup");
        Assert.False(failedStatus.GetProperty("lastBackupSucceeded").GetBoolean());
        string backupError = failedStatus.GetProperty("lastBackupError").GetString()!;
        Assert.Contains("vault unavailable", backupError);
        Assert.DoesNotContain("gh-token-secret", backupError);
        Assert.Contains(BackupSettings.SecretMask, backupError);
        Assert.True(failedStatus.GetProperty("pendingChanges").GetBoolean());

        switchable.Fail = false;
        delay.Complete(0);
        await WaitForIdleAsync(backups);
        var recoveredStatus = await GetJsonAsync(client, "/api/backup");
        Assert.True(recoveredStatus.GetProperty("lastBackupSucceeded").GetBoolean());
        Assert.Equal(JsonValueKind.Null, recoveredStatus.GetProperty("lastBackupError").ValueKind);
        Assert.False(recoveredStatus.GetProperty("pendingChanges").GetBoolean());

        var vault = await ReadVaultAsync(context, settings);
        Assert.Contains("failed", ReadTags(await ReadDatabaseFromVaultAsync(vault)));

        await CreateTagAsync(client, "recovered");
        TimeSpan nextDelay = await delay.WaitForRequestAsync(1, TimeoutToken());
        Assert.Equal(TimeSpan.FromMinutes(10), nextDelay);
        delay.Complete(1);
        await WaitForIdleAsync(backups);
        vault = await ReadVaultAsync(context, settings);
        Assert.Contains("recovered", ReadTags(await ReadDatabaseFromVaultAsync(vault)));
    }

    [Fact]
    public async Task Backup_FailsWhenNoProviderIsAvailableAndRecoversOnRetry()
    {
        using var context = new BackupTestContext();
        var delay = new ManualBackupDelay(context.Clock);
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(delay)
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings();
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        context.Harness.Provider(BackupProviderCatalog.GitHub).ListFailureHook =
            _ => new IOException("provider down");
        await CreateTagAsync(client, "unavailable");
        await delay.WaitForRequestAsync(0, TimeoutToken());

        var status = await GetJsonAsync(client, "/api/backup");
        Assert.False(status.GetProperty("lastBackupSucceeded").GetBoolean());
        Assert.Contains(
            "No backup storage provider is available",
            status.GetProperty("lastBackupError").GetString());
        Assert.True(status.GetProperty("pendingChanges").GetBoolean());

        context.Harness.Provider(BackupProviderCatalog.GitHub).ListFailureHook = null;
        delay.Complete(0);
        await WaitForIdleAsync(backups);
        var recovered = await GetJsonAsync(client, "/api/backup");
        Assert.True(recovered.GetProperty("lastBackupSucceeded").GetBoolean());
        Assert.Equal(JsonValueKind.Null, recovered.GetProperty("lastBackupError").ValueKind);
        Assert.False(recovered.GetProperty("pendingChanges").GetBoolean());
    }

    [Fact]
    public async Task LocalProvider_BacksUpAndRestoresUsingLocalFolder()
    {
        using var context = new BackupTestContext();
        string vaultFolder = Path.Combine(context.WorkingDirectory, "local-vault");
        var launcher = new FakeBackupRestartLauncher();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock), launcher)
        };
        var client = factory.CreateClient();
        BackupSettings baseSettings = context.CreateSettings(enabled: false);
        BackupProviderSettings local = BackupProviderCatalog.CreateDefaults()
            .Single(provider => provider.Id == BackupProviderCatalog.LocalFileSystem) with
        {
            Enabled = true,
            Root = vaultFolder
        };
        BackupSettings settings = baseSettings with
        {
            Providers = [local]
        };
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "folder.txt"), "folder-backup");
        await CreateTagAsync(client, "folder-tag");
        await WaitForIdleAsync(backups);

        var status = await GetJsonAsync(client, "/api/backup");
        Assert.True(status.GetProperty("lastBackupSucceeded").GetBoolean());
        string[] storedFiles = Directory.GetFiles(vaultFolder, "*", SearchOption.AllDirectories);
        Assert.NotEmpty(storedFiles);
        foreach (string storedFile in storedFiles)
        {
            byte[] bytes = await File.ReadAllBytesAsync(storedFile);
            Assert.DoesNotContain("folder-backup", Encoding.UTF8.GetString(bytes));
        }

        await SaveSettingsAsync(client, settings with { Copies = 0 });
        await CreateTagAsync(client, "local-only");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "folder.txt"), "local");
        await SaveSettingsAsync(client, settings);

        var restore = await client.PostAsync("/api/backup/restore", content: null);
        Assert.True(restore.IsSuccessStatusCode, await restore.Content.ReadAsStringAsync());
        Assert.True((await GetJsonAsync(restore)).GetProperty("lastRestoreSucceeded").GetBoolean());
        Assert.Equal(1, launcher.LaunchCount);
        var tags = await GetJsonAsync(client, "/api/tags");
        string[] names = tags.EnumerateArray().Select(item => item.GetProperty("name").GetString()!).ToArray();
        Assert.Contains("folder-tag", names);
        Assert.DoesNotContain("local-only", names);
        Assert.Equal("folder-backup", await File.ReadAllTextAsync(Path.Combine(factory.UploadsPath, "folder.txt")));
    }

    [Fact]
    public async Task Restore_IsRejectedWhenBackupsAreDisabled()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var restore = await client.PostAsync("/api/backup/restore", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, restore.StatusCode);
        Assert.Contains("Backups are not configured", await restore.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Backup_SupportsPassphraseAndSaltEncryption()
    {
        using var context = new BackupTestContext();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock))
        };
        var client = factory.CreateClient();
        BackupSettings settings = context.CreateSettings(encryptionKey: "") with
        {
            EncryptionPassphrase = "correct horse battery staple",
            EncryptionSalt = Convert.ToBase64String(Enumerable.Range(1, 16).Select(value => (byte)value).ToArray())
        };
        await SaveSettingsAsync(client, settings);
        var backups = factory.Services.GetRequiredService<IBackupService>();

        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "secret.txt"), "secret");
        await CreateTagAsync(client, "encrypted");
        await WaitForIdleAsync(backups);

        var status = await GetJsonAsync(client, "/api/backup");
        Assert.True(status.GetProperty("lastBackupSucceeded").GetBoolean());
        Assert.Equal(BackupSettings.SecretMask, status.GetProperty("settings").GetProperty("encryptionPassphrase").GetString());
        Assert.Equal(BackupSettings.SecretMask, status.GetProperty("settings").GetProperty("encryptionSalt").GetString());

        var vault = await ReadVaultAsync(context, settings);
        Assert.Contains("linkstorage.db", vault.Keys);
        Assert.Equal("secret", Encoding.UTF8.GetString(vault["wwwroot/uploads/secret.txt"]));
        Assert.Contains("encrypted", ReadTags(await ReadDatabaseFromVaultAsync(vault)));
    }

    [Fact]
    public async Task StartupRestore_FailureLeavesLocalStorageUntouchedAndReportsError()
    {
        using var context = new BackupTestContext();
        BackupSettings settings = context.CreateSettings();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = context.ConfigureServices(new AutoAdvanceBackupDelay(context.Clock))
        };
        factory.WriteBackupSettings(settings);
        var client = factory.CreateClient();

        var tags = await GetJsonAsync(client, "/api/tags");
        Assert.Equal(0, tags.GetArrayLength());
        Assert.True(File.Exists(factory.DatabasePath));

        var status = await GetJsonAsync(client, "/api/backup");
        Assert.False(status.GetProperty("lastRestoreSucceeded").GetBoolean());
        Assert.Contains(
            "No database backup was found in the vault",
            status.GetProperty("lastRestoreError").GetString());
    }

    [Fact]
    public async Task Backup_UsesLastWriteWinsWhenAnotherDeviceUpdatedVault()
    {
        var harness = new TestVaultHarness();
        using var contextA = new BackupTestContext(harness);
        using var contextB = new BackupTestContext(harness);
        using var contextC = new BackupTestContext(harness);

        BackupSettings settingsA = contextA.CreateSettings();
        using (var factoryA = new TestAppFactory
        {
            ConfigureTestServices = contextA.ConfigureServices(new AutoAdvanceBackupDelay(contextA.Clock))
        })
        {
            var clientA = factoryA.CreateClient();
            await SaveSettingsAsync(clientA, settingsA);
            var backupsA = factoryA.Services.GetRequiredService<IBackupService>();
            await File.WriteAllTextAsync(Path.Combine(factoryA.UploadsPath, "shared.txt"), "old");
            await CreateTagAsync(clientA, "old-device");
            await WaitForIdleAsync(backupsA);
        }

        BackupSettings settingsB = contextB.CreateSettings();
        using (var factoryB = new TestAppFactory
        {
            ConfigureTestServices = contextB.ConfigureServices(new AutoAdvanceBackupDelay(contextB.Clock))
        })
        {
            var clientB = factoryB.CreateClient();
            await SaveSettingsAsync(clientB, settingsB);
            var backupsB = factoryB.Services.GetRequiredService<IBackupService>();
            await File.WriteAllTextAsync(Path.Combine(factoryB.UploadsPath, "shared.txt"), "new");
            await CreateTagAsync(clientB, "new-device");
            await WaitForIdleAsync(backupsB);
            Assert.True((await GetJsonAsync(clientB, "/api/backup")).GetProperty("lastBackupSucceeded").GetBoolean());
        }

        BackupSettings settingsC = contextC.CreateSettings();
        var vault = await ReadVaultAsync(contextC, settingsC);
        byte[] database = await ReadDatabaseFromVaultAsync(vault);
        HashSet<string> tags = ReadTags(database);
        Assert.Contains("new-device", tags);
        Assert.DoesNotContain("old-device", tags);
        Assert.Equal("new", Encoding.UTF8.GetString(vault["wwwroot/uploads/shared.txt"]));
    }

    private static async Task AssertBadSettingsAsync(HttpClient client, object payload, string? expectedMessage = null)
    {
        var response = await client.PutAsJsonAsync("/api/backup/settings", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        if (expectedMessage is not null)
        {
            Assert.Contains(expectedMessage, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task SaveSettingsAsync(HttpClient client, BackupSettings settings)
    {
        var response = await client.PutAsJsonAsync(
            "/api/backup/settings",
            BackupTestContext.SettingsPayload(settings));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var status = await GetJsonAsync(response);
        Assert.Equal(settings.Copies > 0, status.GetProperty("enabled").GetBoolean());
    }

    private static async Task CreateTagAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/tags", new { name });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await GetJsonAsync(response);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await GetJsonAsync(response);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<byte[]> CreateDatabaseSnapshotAsync(string tagName)
    {
        string snapshotPath = Path.Combine(Path.GetTempPath(), $"linkstorage-snapshot-{Guid.NewGuid():N}.db");
        try
        {
            using var factory = new TestAppFactory();
            var client = factory.CreateClient();
            await CreateTagAsync(client, tagName);
            SqliteConnection.ClearAllPools();
            await using (var source = new SqliteConnection($"Data Source={factory.DatabasePath};Pooling=False"))
            await using (var destination = new SqliteConnection($"Data Source={snapshotPath};Mode=ReadWriteCreate;Pooling=False"))
            {
                await source.OpenAsync();
                await destination.OpenAsync();
                source.BackupDatabase(destination);
            }

            return await File.ReadAllBytesAsync(snapshotPath);
        }
        finally
        {
            File.Delete(snapshotPath);
        }
    }

    private static async Task WaitForIdleAsync(IBackupService backups)
    {
        using var timeout = TimeoutTokenSource();
        await backups.WaitForIdleAsync(timeout.Token);
    }

    private static CancellationToken TimeoutToken()
    {
        var source = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        return source.Token;
    }

    private static CancellationTokenSource TimeoutTokenSource() => new(TimeSpan.FromSeconds(30));

    private static async Task<Dictionary<string, byte[]>> ReadVaultAsync(
        BackupTestContext context,
        BackupSettings settings) =>
        await BackupTestContext.ReadVaultAsync(
            settings,
            context.Harness,
            context.WorkingDirectory);

    private static async Task<byte[]> ReadVaultDatabaseAsync(
        BackupTestContext context,
        BackupSettings settings)
    {
        var vault = await ReadVaultAsync(context, settings);
        return await ReadDatabaseFromVaultAsync(vault);
    }

    private static async Task<byte[]> ReadDatabaseFromVaultAsync(Dictionary<string, byte[]> vault)
    {
        Assert.True(vault.TryGetValue("linkstorage.db", out byte[]? database), "The vault has no database snapshot.");
        string path = Path.Combine(Path.GetTempPath(), $"linkstorage-vault-read-{Guid.NewGuid():N}.db");
        try
        {
            await File.WriteAllBytesAsync(path, database!);
            await using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM Tags ORDER BY name";
            var names = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                names.Add(reader.GetString(0));
            }

            await using var check = connection.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'LinkSearch'";
            Assert.Equal(1L, (long)(await check.ExecuteScalarAsync() ?? 0L));
            return database!;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static HashSet<string> ReadTags(byte[] database)
    {
        string path = Path.Combine(Path.GetTempPath(), $"linkstorage-tags-read-{Guid.NewGuid():N}.db");
        try
        {
            File.WriteAllBytes(path, database);
            using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM Tags";
            var names = new HashSet<string>(StringComparer.Ordinal);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                names.Add(reader.GetString(0));
            }

            return names;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void AssertNoRestoreLeftovers(TestAppFactory factory)
    {
        string? databaseDirectory = Path.GetDirectoryName(factory.DatabasePath);
        if (!string.IsNullOrEmpty(databaseDirectory))
        {
            string prefix = Path.GetFileName(factory.DatabasePath);
            Assert.DoesNotContain(
                Directory.EnumerateFileSystemEntries(databaseDirectory),
                entry => Path.GetFileName(entry).StartsWith(prefix + ".restore-", StringComparison.Ordinal));
        }

        string? uploadsParent = Path.GetDirectoryName(factory.UploadsPath.TrimEnd(Path.DirectorySeparatorChar));
        if (!string.IsNullOrEmpty(uploadsParent))
        {
            string uploadsName = Path.GetFileName(factory.UploadsPath.TrimEnd(Path.DirectorySeparatorChar));
            Assert.DoesNotContain(
                Directory.EnumerateFileSystemEntries(uploadsParent),
                entry => Path.GetFileName(entry).StartsWith(uploadsName + ".restore-", StringComparison.Ordinal));
        }
    }
}
