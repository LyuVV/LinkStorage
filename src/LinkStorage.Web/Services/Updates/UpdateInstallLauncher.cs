using System.Diagnostics;
using System.Text.Json;
using AppUp;

namespace LinkStorage.Web.Services.Updates;

public interface IUpdateInstallLauncher
{
    void Launch(DownloadedUpdate update);
}

public interface IUpdateShutdownScheduler
{
    void ScheduleShutdown(TimeSpan delay);
}

public interface IUpdateProcessStarter
{
    IDisposable? Start(ProcessStartInfo startInfo);
}

public sealed class UpdateProcessStarter : IUpdateProcessStarter
{
    public IDisposable? Start(ProcessStartInfo startInfo) => Process.Start(startInfo);
}

public sealed class UpdateInstallLauncher : IUpdateInstallLauncher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly IConfiguration _configuration;
    private readonly IUpdateProcessStarter _processStarter;
    private readonly string _applicationDirectory;
    private readonly string _mainExecutablePath;

    public UpdateInstallLauncher(IConfiguration configuration, IUpdateProcessStarter processStarter)
    {
        _configuration = configuration;
        _processStarter = processStarter;
        _applicationDirectory = ResolveApplicationDirectory(configuration);
        _mainExecutablePath = ResolveMainExecutablePath(configuration, _applicationDirectory);
    }

    public void Launch(DownloadedUpdate update)
    {
        string helperPath = ResolveHelperPath(_configuration, _applicationDirectory);
        if (!File.Exists(helperPath))
        {
            throw new InvalidOperationException(
                $"Update helper was not found at '{helperPath}'. Publish the application with its updater helper.");
        }

        string tempDirectory = Path.Combine(Path.GetTempPath(), "LinkStorage", "updates");
        Directory.CreateDirectory(tempDirectory);
        string jobId = Guid.NewGuid().ToString("N");
        string jobPath = Path.Combine(tempDirectory, $"job-{jobId}.json");
        string resultPath = Path.Combine(tempDirectory, $"job-{jobId}.result.json");

        var job = new UpdateInstallJob(
            update.FilePath,
            _applicationDirectory,
            _mainExecutablePath,
            update.Release.TagName,
            update.Release.Name,
            update.Release.HtmlUrl,
            update.Asset.Name,
            update.Asset.Size,
            resultPath,
            Environment.GetCommandLineArgs().Skip(1).ToArray(),
            Environment.CurrentDirectory);
        File.WriteAllText(jobPath, JsonSerializer.Serialize(job, JsonOptions));

        string runtimeParent = Path.Combine(Path.GetTempPath(), "LinkStorage", "updater-runtime");
        string runtimeDirectory = Path.Combine(runtimeParent, jobId);
        try
        {
            Directory.CreateDirectory(runtimeDirectory);
            CopyDirectory(Path.GetDirectoryName(helperPath)!, runtimeDirectory);
        }
        catch (Exception exception)
        {
            TryDeleteDirectory(runtimeDirectory);
            throw new InvalidOperationException(
                $"Failed to prepare the update helper runtime: {exception.Message}", exception);
        }

        CleanupOldRuntimeDirectories(runtimeParent, runtimeDirectory);
        string relocatedHelperPath = Path.Combine(runtimeDirectory, Path.GetFileName(helperPath));

        var startInfo = new ProcessStartInfo
        {
            FileName = relocatedHelperPath,
            WorkingDirectory = runtimeDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(jobPath);

        try
        {
            using IDisposable? process = _processStarter.Start(startInfo);
            if (process is null)
            {
                throw new InvalidOperationException("Failed to start the update helper process.");
            }
        }
        catch
        {
            TryDeleteDirectory(runtimeDirectory);
            throw;
        }
    }

    private static void CopyDirectory(string sourcePath, string destinationPath)
    {
        Directory.CreateDirectory(destinationPath);
        foreach (string directory in Directory.GetDirectories(sourcePath, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(sourcePath, directory);
            Directory.CreateDirectory(Path.Combine(destinationPath, relative));
        }

        foreach (string file in Directory.GetFiles(sourcePath, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(sourcePath, file);
            File.Copy(file, Path.Combine(destinationPath, relative), overwrite: true);
        }
    }

    private static void CleanupOldRuntimeDirectories(string runtimeParent, string currentDirectory)
    {
        if (!Directory.Exists(runtimeParent))
        {
            return;
        }

        foreach (string directory in Directory.GetDirectories(runtimeParent))
        {
            if (string.Equals(directory, currentDirectory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            TryDeleteDirectory(directory);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string ResolveApplicationDirectory(IConfiguration configuration)
    {
        string? configured = configuration["Updater:ApplicationDirectory"];
        return string.IsNullOrWhiteSpace(configured)
            ? Path.GetFullPath(AppContext.BaseDirectory)
            : Path.GetFullPath(configured);
    }

    private static string ResolveMainExecutablePath(IConfiguration configuration, string applicationDirectory)
    {
        string? configured = configuration["Updater:MainExecutablePath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        string executableName = OperatingSystem.IsWindows() ? "LinkStorage.Web.exe" : "LinkStorage.Web";
        string candidate = Path.Combine(applicationDirectory, executableName);
        if (File.Exists(candidate))
        {
            return candidate;
        }

        return Environment.ProcessPath ?? candidate;
    }

    private static string ResolveHelperPath(IConfiguration configuration, string applicationDirectory)
    {
        string? configured = configuration["Updater:HelperPath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        string helperName = OperatingSystem.IsWindows() ? "LinkStorage.Updater.exe" : "LinkStorage.Updater";
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "updater", helperName),
            Path.Combine(AppContext.BaseDirectory, helperName),
            Path.Combine(applicationDirectory, "updater", helperName),
            Path.Combine(applicationDirectory, helperName)
        ];
        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
    }

    private sealed record UpdateInstallJob(
        string FilePath,
        string ApplicationDirectory,
        string MainExecutablePath,
        string TagName,
        string? ReleaseName,
        string? HtmlUrl,
        string AssetName,
        long AssetSize,
        string? ResultPath,
        string[]? Arguments,
        string? WorkingDirectory);
}

public sealed class UpdateShutdownScheduler : IUpdateShutdownScheduler
{
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<UpdateShutdownScheduler> _logger;

    public UpdateShutdownScheduler(IHostApplicationLifetime lifetime, ILogger<UpdateShutdownScheduler> logger)
    {
        _lifetime = lifetime;
        _logger = logger;
    }

    public void ScheduleShutdown(TimeSpan delay)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay);
                }

                _lifetime.StopApplication();
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Failed to stop the application after scheduling an update install.");
            }
        });
    }
}
