using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AppUp;
using LinkStorage.Web.Services.Updates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinkStorage.Tests;

public class UpdateTests
{
    [Fact]
    public void UpdateSource_UsesPrivateAssetAwareGitHubSource()
    {
        using var factory = new TestAppFactory();

        var source = factory.Services.GetRequiredService<IUpdateSource>();

        Assert.IsType<LinkStorageGitHubUpdateSource>(source);
    }

    [Fact]
    public async Task GetUpdates_ReturnsSettingsAndCurrentVersion()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var status = await GetJsonAsync(client, "/api/updates");

        Assert.Equal("0.8.3", status.GetProperty("currentVersion").GetString());
        var settings = status.GetProperty("settings");
        Assert.Equal("manual", settings.GetProperty("checkMode").GetString());
        Assert.Equal(60, settings.GetProperty("checkIntervalMinutes").GetInt32());
        Assert.False(settings.GetProperty("notificationsEnabled").GetBoolean());
        Assert.Equal(string.Empty, settings.GetProperty("downloadFolder").GetString());
        Assert.False(string.IsNullOrWhiteSpace(settings.GetProperty("defaultDownloadFolder").GetString()));

        var check = status.GetProperty("check");
        Assert.False(check.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, check.GetProperty("lastCheckedAt").ValueKind);
        Assert.False(status.GetProperty("download").GetProperty("inProgress").GetBoolean());
        Assert.False(status.GetProperty("install").GetProperty("scheduled").GetBoolean());
    }

    [Fact]
    public async Task UpdateSettings_PersistsAndValidates()
    {
        string downloadFolder = Path.Combine(Path.GetTempPath(), $"linkstorage-downloads-{Guid.NewGuid():N}");
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/updates/settings", new
        {
            checkMode = "interval",
            checkIntervalMinutes = 15,
            notificationsEnabled = true,
            downloadFolder
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var saved = await GetJsonAsync(response);
        var settings = saved.GetProperty("settings");
        Assert.Equal("interval", settings.GetProperty("checkMode").GetString());
        Assert.Equal(15, settings.GetProperty("checkIntervalMinutes").GetInt32());
        Assert.True(settings.GetProperty("notificationsEnabled").GetBoolean());
        Assert.Equal(downloadFolder, settings.GetProperty("downloadFolder").GetString());

        var reloaded = await GetJsonAsync(client, "/api/updates");
        Assert.Equal("interval", reloaded.GetProperty("settings").GetProperty("checkMode").GetString());
        Assert.Equal(15, reloaded.GetProperty("settings").GetProperty("checkIntervalMinutes").GetInt32());

        var store = factory.Services.GetRequiredService<UpdateSettingsStore>();
        Assert.True(File.Exists(store.FilePath));
        Assert.Contains("interval", await File.ReadAllTextAsync(store.FilePath));

        var badMode = await client.PutAsJsonAsync("/api/updates/settings", new
        {
            checkMode = "sometimes",
            checkIntervalMinutes = 15,
            notificationsEnabled = false,
            downloadFolder = ""
        });
        Assert.Equal(HttpStatusCode.BadRequest, badMode.StatusCode);
        Assert.Contains("checkMode", await badMode.Content.ReadAsStringAsync());

        var badInterval = await client.PutAsJsonAsync("/api/updates/settings", new
        {
            checkMode = "interval",
            checkIntervalMinutes = 0,
            notificationsEnabled = false,
            downloadFolder = ""
        });
        Assert.Equal(HttpStatusCode.BadRequest, badInterval.StatusCode);

        var badFolder = await client.PutAsJsonAsync("/api/updates/settings", new
        {
            checkMode = "manual",
            checkIntervalMinutes = 60,
            notificationsEnabled = false,
            downloadFolder = "C:\\bad\0path"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badFolder.StatusCode);
    }

    [Fact]
    public async Task CheckDownloadAndInstall_UseUpdaterAndLauncher()
    {
        string downloadFolder = Path.Combine(Path.GetTempPath(), $"linkstorage-downloads-{Guid.NewGuid():N}");
        var asset = new ReleaseAsset("LinkStorage-0.9.0-win-x64.zip", 2048, "https://example.test/update.zip", "application/zip");
        var release = new ReleaseInfo(
            "LinkStorage-0.9.0",
            "LinkStorage 0.9.0",
            "https://example.test/releases/0.9.0",
            "Release notes for 0.9.0.",
            false,
            DateTimeOffset.UtcNow,
            [asset]);
        var updater = new StubUpdater
        {
            CheckResult = UpdateCheckResult.Success("0.8.0", release, true, "Update available: LinkStorage-0.9.0."),
            DownloadHandler = (destination, _, _) =>
            {
                Assert.NotNull(destination);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllBytes(destination, [1, 2, 3]);
                return Task.FromResult(DownloadResult.Success(new DownloadedUpdate(release, asset, destination)));
            }
        };
        var launcher = new FakeLauncher();
        var scheduler = new FakeShutdownScheduler();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IUpdater>();
                services.AddSingleton<IUpdater>(updater);
                services.RemoveAll<IUpdateInstallLauncher>();
                services.AddSingleton<IUpdateInstallLauncher>(launcher);
                services.RemoveAll<IUpdateShutdownScheduler>();
                services.AddSingleton<IUpdateShutdownScheduler>(scheduler);
            }
        };
        var client = factory.CreateClient();
        try
        {
            var settingsResponse = await client.PutAsJsonAsync("/api/updates/settings", new
            {
                checkMode = "manual",
                checkIntervalMinutes = 60,
                notificationsEnabled = false,
                downloadFolder
            });
            Assert.True(settingsResponse.IsSuccessStatusCode);

            var checkedStatus = await PostJsonAsync(client, "/api/updates/check");
            var check = checkedStatus.GetProperty("check");
            Assert.True(check.GetProperty("succeeded").GetBoolean());
            Assert.True(check.GetProperty("updateAvailable").GetBoolean());
            Assert.Equal("Update available: LinkStorage-0.9.0.", check.GetProperty("message").GetString());
            Assert.NotEqual(JsonValueKind.Null, check.GetProperty("lastCheckedAt").ValueKind);
            var releaseJson = checkedStatus.GetProperty("release");
            Assert.Equal("0.9.0", releaseJson.GetProperty("version").GetString());
            Assert.Equal("LinkStorage-0.9.0", releaseJson.GetProperty("tagName").GetString());
            Assert.Equal("LinkStorage-0.9.0-win-x64.zip", releaseJson.GetProperty("assetName").GetString());
            Assert.Equal("Release notes for 0.9.0.", releaseJson.GetProperty("notes").GetString());

            var downloadedStatus = await PostJsonAsync(client, "/api/updates/download");
            var download = downloadedStatus.GetProperty("download");
            Assert.True(download.GetProperty("succeeded").GetBoolean());
            Assert.Equal("0.9.0", download.GetProperty("version").GetString());
            string expectedPath = Path.Combine(downloadFolder, asset.Name);
            Assert.Equal(expectedPath, download.GetProperty("filePath").GetString());
            Assert.Equal(expectedPath, updater.LastDownloadDestination);
            Assert.True(File.Exists(expectedPath));

            var installedStatus = await PostJsonAsync(client, "/api/updates/install");
            var install = installedStatus.GetProperty("install");
            Assert.True(install.GetProperty("scheduled").GetBoolean());
            Assert.Contains("0.9.0", install.GetProperty("message").GetString());
            Assert.NotNull(launcher.Launched);
            Assert.Equal(expectedPath, launcher.Launched!.FilePath);
            Assert.Equal("LinkStorage-0.9.0", launcher.Launched.Release.TagName);
            Assert.Equal(1, launcher.LaunchCount);
            Assert.Equal(TimeSpan.FromMilliseconds(1), scheduler.Delay);

            var repeatedStatus = await PostJsonAsync(client, "/api/updates/install");
            Assert.True(repeatedStatus.GetProperty("install").GetProperty("scheduled").GetBoolean());
            Assert.Equal(1, launcher.LaunchCount);
        }
        finally
        {
            if (Directory.Exists(downloadFolder))
            {
                Directory.Delete(downloadFolder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Check_WhenUpdaterFails_ReturnsFailedStatus()
    {
        var updater = new StubUpdater
        {
            CheckResult = UpdateCheckResult.Failed("Network down.")
        };
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IUpdater>();
                services.AddSingleton<IUpdater>(updater);
            }
        };
        var client = factory.CreateClient();

        var status = await PostJsonAsync(client, "/api/updates/check");
        var check = status.GetProperty("check");

        Assert.False(check.GetProperty("succeeded").GetBoolean());
        Assert.Equal("Network down.", check.GetProperty("message").GetString());
        Assert.False(check.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("release").ValueKind);
    }

    [Fact]
    public async Task DownloadFailure_IsReportedAndBlocksInstall()
    {
        string downloadFolder = Path.Combine(Path.GetTempPath(), $"linkstorage-downloads-{Guid.NewGuid():N}");
        var asset = new ReleaseAsset("LinkStorage-0.9.0-win-x64.zip", 2048, "https://example.test/update.zip", "application/zip");
        var release = new ReleaseInfo(
            "LinkStorage-0.9.0",
            "LinkStorage 0.9.0",
            "https://example.test/releases/0.9.0",
            null,
            false,
            DateTimeOffset.UtcNow,
            [asset]);
        var updater = new StubUpdater
        {
            CheckResult = UpdateCheckResult.Success("0.8.0", release, true, "Update available."),
            DownloadHandler = (_, _, _) => Task.FromResult(DownloadResult.Failed("Disk full."))
        };
        var launcher = new FakeLauncher();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IUpdater>();
                services.AddSingleton<IUpdater>(updater);
                services.RemoveAll<IUpdateInstallLauncher>();
                services.AddSingleton<IUpdateInstallLauncher>(launcher);
            }
        };
        var client = factory.CreateClient();
        try
        {
            await client.PutAsJsonAsync("/api/updates/settings", new
            {
                checkMode = "manual",
                checkIntervalMinutes = 60,
                notificationsEnabled = false,
                downloadFolder
            });

            var status = await PostJsonAsync(client, "/api/updates/download");
            var download = status.GetProperty("download");
            Assert.False(download.GetProperty("succeeded").GetBoolean());
            Assert.Equal("Disk full.", download.GetProperty("error").GetString());
            Assert.Equal(JsonValueKind.Null, download.GetProperty("filePath").ValueKind);

            var installResponse = await client.PostAsync("/api/updates/install", content: null);
            Assert.Equal(HttpStatusCode.BadRequest, installResponse.StatusCode);
            Assert.Contains("Disk full.", await installResponse.Content.ReadAsStringAsync());
            Assert.Equal(0, launcher.LaunchCount);
        }
        finally
        {
            if (Directory.Exists(downloadFolder))
            {
                Directory.Delete(downloadFolder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task InstallLauncherFailure_IsReportedWithoutSchedulingShutdown()
    {
        string downloadFolder = Path.Combine(Path.GetTempPath(), $"linkstorage-downloads-{Guid.NewGuid():N}");
        var asset = new ReleaseAsset("LinkStorage-0.9.0-win-x64.zip", 2048, "https://example.test/update.zip", "application/zip");
        var release = new ReleaseInfo(
            "LinkStorage-0.9.0",
            "LinkStorage 0.9.0",
            "https://example.test/releases/0.9.0",
            null,
            false,
            DateTimeOffset.UtcNow,
            [asset]);
        var updater = new StubUpdater
        {
            CheckResult = UpdateCheckResult.Success("0.8.0", release, true, "Update available."),
            DownloadHandler = (destination, _, _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination!)!);
                File.WriteAllBytes(destination!, [1, 2, 3]);
                return Task.FromResult(DownloadResult.Success(new DownloadedUpdate(release, asset, destination!)));
            }
        };
        var launcher = new FakeLauncher
        {
            Failure = new InvalidOperationException("Helper is missing.")
        };
        var scheduler = new FakeShutdownScheduler();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IUpdater>();
                services.AddSingleton<IUpdater>(updater);
                services.RemoveAll<IUpdateInstallLauncher>();
                services.AddSingleton<IUpdateInstallLauncher>(launcher);
                services.RemoveAll<IUpdateShutdownScheduler>();
                services.AddSingleton<IUpdateShutdownScheduler>(scheduler);
            }
        };
        var client = factory.CreateClient();
        try
        {
            await client.PutAsJsonAsync("/api/updates/settings", new
            {
                checkMode = "manual",
                checkIntervalMinutes = 60,
                notificationsEnabled = false,
                downloadFolder
            });

            var status = await PostJsonAsync(client, "/api/updates/install");
            var install = status.GetProperty("install");

            Assert.False(install.GetProperty("scheduled").GetBoolean());
            Assert.False(install.GetProperty("inProgress").GetBoolean());
            Assert.Equal("Helper is missing.", install.GetProperty("error").GetString());
            Assert.Null(scheduler.Delay);
        }
        finally
        {
            if (Directory.Exists(downloadFolder))
            {
                Directory.Delete(downloadFolder, recursive: true);
            }
        }
    }

    [Fact]
    public void UpdateInstallLauncher_WhenHelperMissing_Throws()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"linkstorage-launcher-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Updater:ApplicationDirectory"] = directory,
                    ["Updater:MainExecutablePath"] = Path.Combine(directory, "LinkStorage.Web.exe"),
                    ["Updater:HelperPath"] = Path.Combine(directory, "missing", "LinkStorage.Updater.exe")
                })
                .Build();
            var launcher = new UpdateInstallLauncher(configuration, new FakeProcessStarter());
            var asset = new ReleaseAsset("LinkStorage-0.9.0-win-x64.zip", 10, null, null);
            var release = new ReleaseInfo("LinkStorage-0.9.0", null, null, null, false, null, [asset]);
            var update = new DownloadedUpdate(release, asset, Path.Combine(directory, asset.Name));

            var exception = Assert.Throws<InvalidOperationException>(() => launcher.Launch(update));

            Assert.Contains("Update helper was not found", exception.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void UpdateInstallLauncher_RelocatesHelperAndWritesJobFile()
    {
        string root = Path.Combine(Path.GetTempPath(), $"linkstorage-launcher-{Guid.NewGuid():N}");
        string appDirectory = Path.Combine(root, "app");
        string helperDirectory = Path.Combine(appDirectory, "updater");
        Directory.CreateDirectory(appDirectory);
        Directory.CreateDirectory(helperDirectory);
        string mainExecutable = Path.Combine(appDirectory, "LinkStorage.Web.exe");
        string helperPath = Path.Combine(helperDirectory, "LinkStorage.Updater.exe");
        File.WriteAllText(mainExecutable, "stub");
        File.WriteAllText(helperPath, "stub");
        File.WriteAllText(Path.Combine(helperDirectory, "AppUp.dll"), "dependency");
        string updatePath = Path.Combine(root, "update.zip");
        File.WriteAllBytes(updatePath, [1, 2, 3]);
        string? runtimeDirectory = null;
        string? jobPath = null;
        try
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Updater:ApplicationDirectory"] = appDirectory
                })
                .Build();
            var starter = new FakeProcessStarter();
            var launcher = new UpdateInstallLauncher(configuration, starter);
            var asset = new ReleaseAsset("LinkStorage-0.9.0-win-x64.zip", 3, "https://example.test/update.zip", "application/zip");
            var release = new ReleaseInfo(
                "LinkStorage-0.9.0",
                "LinkStorage 0.9.0",
                "https://example.test/releases/0.9.0",
                null,
                false,
                DateTimeOffset.UtcNow,
                [asset]);
            var update = new DownloadedUpdate(release, asset, updatePath);

            launcher.Launch(update);

            ProcessStartInfo startInfo = Assert.Single(starter.Started);
            runtimeDirectory = Path.GetDirectoryName(startInfo.FileName)!;
            jobPath = Assert.Single(startInfo.ArgumentList);
            Assert.NotEqual(helperDirectory, runtimeDirectory);
            Assert.Equal("LinkStorage.Updater.exe", Path.GetFileName(startInfo.FileName));
            Assert.True(File.Exists(startInfo.FileName));
            Assert.True(File.Exists(Path.Combine(runtimeDirectory, "AppUp.dll")));
            Assert.Equal(runtimeDirectory, startInfo.WorkingDirectory);
            Assert.True(File.Exists(jobPath));

            using var jobDocument = JsonDocument.Parse(File.ReadAllText(jobPath));
            JsonElement job = jobDocument.RootElement;
            Assert.Equal(updatePath, job.GetProperty("filePath").GetString());
            Assert.Equal(appDirectory, job.GetProperty("applicationDirectory").GetString());
            Assert.Equal(mainExecutable, job.GetProperty("mainExecutablePath").GetString());
            Assert.Equal("LinkStorage-0.9.0", job.GetProperty("tagName").GetString());
            Assert.Equal("LinkStorage-0.9.0-win-x64.zip", job.GetProperty("assetName").GetString());
            Assert.Equal(3, job.GetProperty("assetSize").GetInt64());
            Assert.False(string.IsNullOrWhiteSpace(job.GetProperty("resultPath").GetString()));
            Assert.Equal(
                Environment.GetCommandLineArgs().Skip(1),
                job.GetProperty("arguments").EnumerateArray().Select(item => item.GetString()));
            Assert.Equal(Environment.CurrentDirectory, job.GetProperty("workingDirectory").GetString());
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(jobPath))
            {
                File.Delete(jobPath);
            }

            if (!string.IsNullOrWhiteSpace(runtimeDirectory) && Directory.Exists(runtimeDirectory))
            {
                Directory.Delete(runtimeDirectory, recursive: true);
            }

            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void UpdateInstallLauncher_WhenProcessStartFails_ThrowsAndCleansRuntime()
    {
        string root = Path.Combine(Path.GetTempPath(), $"linkstorage-launcher-{Guid.NewGuid():N}");
        string helperDirectory = Path.Combine(root, "helper");
        Directory.CreateDirectory(helperDirectory);
        string helperPath = Path.Combine(helperDirectory, "LinkStorage.Updater.exe");
        File.WriteAllText(helperPath, "stub");
        try
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Updater:ApplicationDirectory"] = root,
                    ["Updater:MainExecutablePath"] = Path.Combine(root, "LinkStorage.Web.exe"),
                    ["Updater:HelperPath"] = helperPath
                })
                .Build();
            var starter = new FakeProcessStarter { ReturnNull = true };
            var launcher = new UpdateInstallLauncher(configuration, starter);
            var asset = new ReleaseAsset("LinkStorage-0.9.0-win-x64.zip", 10, null, null);
            var release = new ReleaseInfo("LinkStorage-0.9.0", null, null, null, false, null, [asset]);
            var update = new DownloadedUpdate(release, asset, Path.Combine(root, asset.Name));

            var exception = Assert.Throws<InvalidOperationException>(() => launcher.Launch(update));

            Assert.Contains("Failed to start the update helper process", exception.Message);
            string jobPath = Assert.Single(Assert.Single(starter.Started).ArgumentList);
            File.Delete(jobPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ShutdownScheduler_StopsApplicationAfterDelay()
    {
        var lifetime = new StubLifetime();
        var scheduler = new UpdateShutdownScheduler(lifetime, NullLogger<UpdateShutdownScheduler>.Instance);

        scheduler.ScheduleShutdown(TimeSpan.FromMilliseconds(1));

        Task completed = await Task.WhenAny(lifetime.Stopped.Task, Task.Delay(5000));
        Assert.Same(lifetime.Stopped.Task, completed);
    }

    [Fact]
    public async Task Download_WhenNoUpdateAvailable_ReturnsBadRequest()
    {
        var updater = new StubUpdater
        {
            CheckResult = UpdateCheckResult.Success("0.8.0", null, false, "No applicable release was found.")
        };
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IUpdater>();
                services.AddSingleton<IUpdater>(updater);
            }
        };
        var client = factory.CreateClient();

        var response = await client.PostAsync("/api/updates/download", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("No update is available", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, updater.CheckCount);
    }

    [Fact]
    public async Task BackgroundService_RunsCheckOnStartupMode()
    {
        var updater = new StubUpdater();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IUpdater>();
                services.AddSingleton<IUpdater>(updater);
            }
        };
        factory.WriteUpdateSettings("startup");
        var client = factory.CreateClient();

        await WaitUntilAsync(async () => updater.CheckCount > 0);

        Assert.Equal(1, updater.CheckCount);
        var status = await GetJsonAsync(client, "/api/updates");
        Assert.Equal("startup", status.GetProperty("settings").GetProperty("checkMode").GetString());
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("check").GetProperty("lastCheckedAt").ValueKind);
    }

    [Fact]
    public async Task BackgroundService_ReactsToIntervalSetting()
    {
        var updater = new StubUpdater();
        using var factory = new TestAppFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IUpdater>();
                services.AddSingleton<IUpdater>(updater);
            }
        };
        var client = factory.CreateClient();
        await Task.Delay(200);
        Assert.Equal(0, updater.CheckCount);

        var response = await client.PutAsJsonAsync("/api/updates/settings", new
        {
            checkMode = "interval",
            checkIntervalMinutes = 120,
            notificationsEnabled = false,
            downloadFolder = ""
        });
        Assert.True(response.IsSuccessStatusCode);

        await WaitUntilAsync(async () => updater.CheckCount > 0);

        Assert.Equal(1, updater.CheckCount);
        var status = await GetJsonAsync(client, "/api/updates");
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("check").GetProperty("lastCheckedAt").ValueKind);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("Condition was not met within the timeout.");
    }

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string url)
    {
        var response = await client.PostAsync(url, content: null);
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
        string body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private sealed class StubUpdater : IUpdater
    {
        private int _checkCount;

        public UpdateCheckResult CheckResult { get; set; } = UpdateCheckResult.Success(
            "0.8.0", null, false, "You are up to date (0.8.0).");

        public Func<string?, IProgress<double>?, CancellationToken, Task<DownloadResult>>? DownloadHandler { get; set; }

        public int CheckCount => Volatile.Read(ref _checkCount);

        public string? LastDownloadDestination { get; private set; }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _checkCount);
            return Task.FromResult(CheckResult);
        }

        public Task<ChangelogResult> GetChangelogAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ChangelogResult.Success("0.8.0", []));

        public Task<DownloadResult> DownloadLatestAsync(
            string? destinationFilePath = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            LastDownloadDestination = destinationFilePath;
            return DownloadHandler is null
                ? Task.FromResult(DownloadResult.Failed("No download handler configured."))
                : DownloadHandler(destinationFilePath, progress, cancellationToken);
        }

        public Task<DownloadResult> DownloadAsync(
            string version,
            string? destinationFilePath = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default) =>
            DownloadLatestAsync(destinationFilePath, progress, cancellationToken);

        public Task<InstallResult> InstallAsync(
            DownloadedUpdate update,
            bool? restart = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(InstallResult.Success("Installed."));

        public Task<UpdateCheckResult> UpdateAsync(
            string? destinationFilePath = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default) =>
            CheckForUpdatesAsync(cancellationToken);

        public void Dispose()
        {
        }
    }

    private sealed class FakeLauncher : IUpdateInstallLauncher
    {
        public DownloadedUpdate? Launched { get; private set; }
        public int LaunchCount { get; private set; }
        public Exception? Failure { get; init; }

        public void Launch(DownloadedUpdate update)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            LaunchCount++;
            Launched = update;
        }
    }

    private sealed class FakeShutdownScheduler : IUpdateShutdownScheduler
    {
        public TimeSpan? Delay { get; private set; }

        public void ScheduleShutdown(TimeSpan delay) => Delay = delay;
    }

    private sealed class FakeProcessStarter : IUpdateProcessStarter
    {
        public List<ProcessStartInfo> Started { get; } = [];
        public bool ReturnNull { get; init; }

        public IDisposable? Start(ProcessStartInfo startInfo)
        {
            Started.Add(startInfo);
            return ReturnNull ? null : new NoopDisposable();
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public TaskCompletionSource<bool> Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => Stopped.TrySetResult(true);
    }
}
