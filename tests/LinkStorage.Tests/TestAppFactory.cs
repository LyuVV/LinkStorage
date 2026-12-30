using System.Text.Json;
using LinkStorage.Web.Services.Backup;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LinkStorage.Tests;

public sealed class TestAppFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(), $"linkstorage-tests-{Guid.NewGuid():N}.db");
    private readonly string _webRootPath = Path.Combine(
        Path.GetTempPath(), $"linkstorage-webroot-{Guid.NewGuid():N}");
    private readonly string _updateSettingsPath = Path.Combine(
        Path.GetTempPath(), $"linkstorage-update-settings-{Guid.NewGuid():N}.json");
    private readonly string _backupSettingsPath = Path.Combine(
        Path.GetTempPath(), $"linkstorage-backup-settings-{Guid.NewGuid():N}.json");
    private readonly string _uploadsPath;

    public TestAppFactory()
    {
        _uploadsPath = Path.Combine(_webRootPath, "uploads");
        Directory.CreateDirectory(_uploadsPath);
        WriteUpdateSettings("manual");
    }

    public Action<IServiceCollection>? ConfigureTestServices { get; init; }

    public string DatabasePath => _databasePath;

    public string UploadsPath => _uploadsPath;

    public string BackupSettingsPath => _backupSettingsPath;

    public void WriteBackupSettings(BackupSettings settings)
    {
        File.WriteAllText(
            _backupSettingsPath,
            JsonSerializer.Serialize(settings, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    public void WriteUpdateSettings(
        string checkMode,
        int checkIntervalMinutes = 60,
        bool notificationsEnabled = false,
        string downloadFolder = "")
    {
        File.WriteAllText(
            _updateSettingsPath,
            JsonSerializer.Serialize(new
            {
                checkMode,
                checkIntervalMinutes,
                notificationsEnabled,
                downloadFolder
            }));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Production);
        builder.UseWebRoot(_webRootPath);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = $"Data Source={_databasePath};Pooling=False",
                ["SeedSampleData"] = "false",
                ["Uploads:Directory"] = _uploadsPath,
                ["UpdateSettings:FilePath"] = _updateSettingsPath,
                ["UpdateSettings:RestartDelayMilliseconds"] = "1",
                ["Backup:SettingsFilePath"] = _backupSettingsPath,
                ["Backup:RestartDelayMilliseconds"] = "1"
            }));
        if (ConfigureTestServices is not null)
        {
            builder.ConfigureTestServices(ConfigureTestServices);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            base.Dispose(disposing);

            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                File.Delete(_databasePath + suffix);
            }

            File.Delete(_updateSettingsPath);
            File.Delete(_backupSettingsPath);
            if (Directory.Exists(_webRootPath))
            {
                Directory.Delete(_webRootPath, recursive: true);
            }
        }
        else
        {
            base.Dispose(disposing);
        }
    }
}
