using System.Diagnostics;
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
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in Environment.GetCommandLineArgs().Skip(1))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using IDisposable? process = _processStarter.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException(
                "The backup was restored, but the application could not be restarted.");
        }

        int delayMilliseconds = _configuration.GetValue("Backup:RestartDelayMilliseconds", 1000);
        _shutdownScheduler.ScheduleShutdown(TimeSpan.FromMilliseconds(Math.Max(0, delayMilliseconds)));
    }
}
