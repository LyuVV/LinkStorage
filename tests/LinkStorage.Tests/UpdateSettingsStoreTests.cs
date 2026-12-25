using LinkStorage.Web.Services;
using LinkStorage.Web.Services.Updates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace LinkStorage.Tests;

public class UpdateSettingsStoreTests
{
    [Fact]
    public void Get_WhenFileMissing_ReturnsDefaults()
    {
        using var workspace = new SettingsWorkspace();
        var store = workspace.CreateStore();

        UpdateSettings settings = store.Get();

        Assert.Equal(UpdateCheckModes.Startup, settings.CheckMode);
        Assert.Equal(UpdateSettings.DefaultIntervalMinutes, settings.CheckIntervalMinutes);
        Assert.False(settings.NotificationsEnabled);
        Assert.Equal(string.Empty, settings.DownloadFolder);
        Assert.Equal(Path.Combine(Path.GetTempPath(), "LinkStorage", "Updates"), store.DefaultDownloadFolder);
        Assert.Equal(Path.Combine(workspace.ContentRoot, "update-settings.json"), store.FilePath);
    }

    [Fact]
    public void Get_WhenFileCorrupt_ReturnsDefaults()
    {
        using var workspace = new SettingsWorkspace();
        File.WriteAllText(workspace.SettingsPath, "{ not valid json");
        var store = workspace.CreateStore();

        UpdateSettings settings = store.Get();

        Assert.Equal(UpdateCheckModes.Startup, settings.CheckMode);
        Assert.Equal(UpdateSettings.DefaultIntervalMinutes, settings.CheckIntervalMinutes);
    }

    [Fact]
    public void Get_WhenStoredValuesInvalid_NormalizesThem()
    {
        using var workspace = new SettingsWorkspace();
        File.WriteAllText(
            workspace.SettingsPath,
            """
            {
              "checkMode": "unexpected",
              "checkIntervalMinutes": 999999,
              "notificationsEnabled": true,
              "downloadFolder": "  downloads  "
            }
            """);
        var store = workspace.CreateStore();

        UpdateSettings settings = store.Get();

        Assert.Equal(UpdateCheckModes.Startup, settings.CheckMode);
        Assert.Equal(UpdateSettings.MaxIntervalMinutes, settings.CheckIntervalMinutes);
        Assert.True(settings.NotificationsEnabled);
        Assert.Equal("downloads", settings.DownloadFolder);
    }

    [Fact]
    public void Save_PersistsSettingsAndRaisesChanged()
    {
        using var workspace = new SettingsWorkspace();
        var store = workspace.CreateStore();
        int changes = 0;
        store.Changed += () => changes++;

        UpdateSettings saved = store.Save(new UpdateSettingsInput(
            " INTERVAL ",
            15,
            true,
            workspace.ContentRoot));

        Assert.Equal(UpdateCheckModes.Interval, saved.CheckMode);
        Assert.Equal(15, saved.CheckIntervalMinutes);
        Assert.True(saved.NotificationsEnabled);
        Assert.Equal(workspace.ContentRoot, saved.DownloadFolder);
        Assert.Equal(1, changes);
        Assert.True(File.Exists(workspace.SettingsPath));

        UpdateSettings loaded = workspace.CreateStore().Get();
        Assert.Equal(saved, loaded);
    }

    [Fact]
    public void Save_WhenInvalid_ThrowsWithoutChangingOrRaisingEvent()
    {
        using var workspace = new SettingsWorkspace();
        var store = workspace.CreateStore();
        int changes = 0;
        store.Changed += () => changes++;

        Assert.Throws<BadRequestException>(() =>
            store.Save(new UpdateSettingsInput("invalid", 60, false, "")));
        Assert.Throws<BadRequestException>(() =>
            store.Save(new UpdateSettingsInput("manual", UpdateSettings.MaxIntervalMinutes + 1, false, "")));
        Assert.Throws<BadRequestException>(() =>
            store.Save(new UpdateSettingsInput("manual", UpdateSettings.MinIntervalMinutes - 1, false, "")));
        Assert.Throws<BadRequestException>(() =>
            store.Save(new UpdateSettingsInput("manual", 60, false, "bad\0path")));

        Assert.Equal(0, changes);
        Assert.Equal(UpdateCheckModes.Startup, store.Get().CheckMode);
        Assert.False(File.Exists(workspace.SettingsPath));
    }

    [Fact]
    public void ResolveDownloadFolder_UsesDefaultOrConfiguredPath()
    {
        using var workspace = new SettingsWorkspace();
        var store = workspace.CreateStore();

        Assert.Equal(store.DefaultDownloadFolder, store.ResolveDownloadFolder(null));
        Assert.Equal(store.DefaultDownloadFolder, store.ResolveDownloadFolder("   "));
        Assert.Equal(
            Path.Combine(workspace.ContentRoot, "custom", "updates"),
            store.ResolveDownloadFolder(Path.Combine("custom", "updates")));
    }

    private sealed class SettingsWorkspace : IDisposable
    {
        public SettingsWorkspace(string? settingsPath = null)
        {
            ContentRoot = Path.Combine(Path.GetTempPath(), $"linkstorage-settings-{Guid.NewGuid():N}");
            Directory.CreateDirectory(ContentRoot);
            SettingsPath = settingsPath ?? Path.Combine(ContentRoot, "update-settings.json");
        }

        public string ContentRoot { get; }
        public string SettingsPath { get; }

        public UpdateSettingsStore CreateStore()
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["UpdateSettings:FilePath"] = SettingsPath
                })
                .Build();
            return new UpdateSettingsStore(new StubEnvironment(ContentRoot), configuration);
        }

        public void Dispose()
        {
            if (Directory.Exists(ContentRoot))
            {
                Directory.Delete(ContentRoot, recursive: true);
            }
        }
    }

    private sealed class StubEnvironment(string contentRoot) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "LinkStorage.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRoot;
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
