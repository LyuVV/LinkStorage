using System.Diagnostics;
using System.Text.Json;
using LinkStorage.Web.Services.Updates;

namespace LinkStorage.Web.Services.Backup;

public interface IBackupRestartLauncher
{
    void Launch();
}

public sealed class BackupRestartLauncher : IBackupRestartLauncher
{
    private readonly IConfiguration _configuration;
    private readonly IUpdateProcessStarter _processStarter;
    private readonly IUpdateShutdownScheduler _shutdownScheduler;

    public BackupRestartLauncher(
        IConfiguration configuration,
        IUpdateProcessStarter processStarter,
        IUpdateShutdownScheduler shutdownScheduler)
    {
        _configuration = configuration;
        _processStarter = processStarter;
        _shutdownScheduler = shutdownScheduler;
    }

    public void Launch()
    {
        string applicationDirectory = AppExecutablePaths.ResolveApplicationDirectory(_configuration);
        string executable = AppExecutablePaths.ResolveMainExecutablePath(_configuration, applicationDirectory);
        var job = new BackupRestartJob(
            Environment.ProcessId,
            executable,
            Environment.CurrentDirectory,
            Environment.GetCommandLineArgs().Skip(1).ToArray(),
            Math.Max(1000, _configuration.GetValue("Backup:RestartWaitTimeoutMilliseconds", 60000)));
        string jobPath = BackupRestartHelper.WriteJob(job);

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(BackupRestartHelper.Argument);
        startInfo.ArgumentList.Add(jobPath);

        try
        {
            using IDisposable? process = _processStarter.Start(startInfo);
            if (process is null)
            {
                throw new InvalidOperationException(
                    "The backup was restored, but the application could not be restarted.");
            }
        }
        catch (Exception exception)
        {
            BackupRestartHelper.TryDeleteJob(jobPath);
            if (exception is InvalidOperationException)
            {
                throw;
            }

            throw new InvalidOperationException(
                "The backup was restored, but the application could not be restarted.",
                exception);
        }

        int delayMilliseconds = _configuration.GetValue("Backup:RestartDelayMilliseconds", 1000);
        _shutdownScheduler.ScheduleShutdown(TimeSpan.FromMilliseconds(Math.Max(0, delayMilliseconds)));
    }
}

internal sealed record BackupRestartJob(
    int ParentProcessId,
    string Executable,
    string WorkingDirectory,
    string[] Arguments,
    int WaitTimeoutMilliseconds);

internal static class BackupRestartHelper
{
    public const string Argument = "--backup-restart-helper";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    public static bool TryGetJobPath(string[] args, out string jobPath)
    {
        if (args.Length >= 2 && string.Equals(args[0], Argument, StringComparison.Ordinal))
        {
            jobPath = args[1];
            return true;
        }

        jobPath = string.Empty;
        return false;
    }

    public static string WriteJob(BackupRestartJob job)
    {
        string directory = Path.Combine(Path.GetTempPath(), "LinkStorage", "restart");
        Directory.CreateDirectory(directory);
        string jobPath = Path.Combine(directory, $"restart-{Guid.NewGuid():N}.json");
        File.WriteAllText(jobPath, JsonSerializer.Serialize(job, JsonOptions));
        return jobPath;
    }

    public static void TryDeleteJob(string jobPath)
    {
        try
        {
            if (File.Exists(jobPath))
            {
                File.Delete(jobPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static async Task<int> RunAsync(string jobPath)
    {
        BackupRestartJob? job;
        try
        {
            job = JsonSerializer.Deserialize<BackupRestartJob>(
                await File.ReadAllTextAsync(jobPath),
                JsonOptions);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Failed to read restart job: {exception.Message}");
            return 2;
        }

        if (job is null
            || string.IsNullOrWhiteSpace(job.Executable)
            || string.IsNullOrWhiteSpace(job.WorkingDirectory))
        {
            Console.Error.WriteLine("Restart job is missing required paths.");
            TryDeleteJob(jobPath);
            return 2;
        }

        bool exited = await WaitForProcessExitAsync(
            job.ParentProcessId,
            TimeSpan.FromMilliseconds(Math.Max(0, job.WaitTimeoutMilliseconds)));
        if (!exited)
        {
            Console.Error.WriteLine("Timed out waiting for the previous application process to exit.");
            TryDeleteJob(jobPath);
            return 1;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = job.Executable,
                WorkingDirectory = job.WorkingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string argument in job.Arguments ?? [])
            {
                startInfo.ArgumentList.Add(argument);
            }

            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                Console.Error.WriteLine("Failed to start the application process.");
                return 1;
            }

            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Failed to start the application process: {exception.Message}");
            return 1;
        }
        finally
        {
            TryDeleteJob(jobPath);
        }
    }

    private static async Task<bool> WaitForProcessExitAsync(int processId, TimeSpan timeout)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            try
            {
                using Process process = Process.GetProcessById(processId);
                if (process.HasExited)
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                return true;
            }
            catch (InvalidOperationException)
            {
                return true;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(PollInterval);
        }
    }
}
