using System.Diagnostics;
using System.Text.Json;
using LinkStorage.Web.Services.Backup;
using LinkStorage.Web.Services.Updates;
using Microsoft.Extensions.Configuration;

namespace LinkStorage.Tests;

public class BackupRestartLauncherTests
{
    [Fact]
    public void Launch_StartsRestartHelperWithJobAndSchedulesShutdown()
    {
        string executable = Path.Combine(Path.GetTempPath(), $"linkstorage-app-{Guid.NewGuid():N}.exe");
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Updater:ApplicationDirectory"] = Path.GetTempPath(),
                ["Updater:MainExecutablePath"] = executable,
                ["Backup:RestartDelayMilliseconds"] = "250",
                ["Backup:RestartWaitTimeoutMilliseconds"] = "45000"
            })
            .Build();
        var starter = new CapturingProcessStarter();
        var scheduler = new CapturingShutdownScheduler();
        var launcher = new BackupRestartLauncher(configuration, starter, scheduler);
        string? jobPath = null;

        try
        {
            launcher.Launch();

            Assert.NotNull(starter.StartInfo);
            Assert.Equal(executable, starter.StartInfo!.FileName);
            Assert.Equal(Environment.CurrentDirectory, starter.StartInfo.WorkingDirectory);
            Assert.False(starter.StartInfo.UseShellExecute);
            Assert.True(starter.StartInfo.CreateNoWindow);
            Assert.Equal(
                [BackupRestartHelper.Argument, starter.StartInfo.ArgumentList[1]],
                starter.StartInfo.ArgumentList);
            Assert.True(starter.Disposed);
            Assert.Equal(TimeSpan.FromMilliseconds(250), scheduler.Delay);

            jobPath = starter.StartInfo.ArgumentList[1];
            Assert.True(File.Exists(jobPath));
            BackupRestartJob job = JsonSerializer.Deserialize<BackupRestartJob>(
                File.ReadAllText(jobPath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(Environment.ProcessId, job.ParentProcessId);
            Assert.Equal(executable, job.Executable);
            Assert.Equal(Environment.CurrentDirectory, job.WorkingDirectory);
            Assert.Equal(Environment.GetCommandLineArgs().Skip(1), job.Arguments);
            Assert.Equal(45000, job.WaitTimeoutMilliseconds);
        }
        finally
        {
            if (jobPath is not null)
            {
                File.Delete(jobPath);
            }
        }
    }

    [Fact]
    public void Launch_FailsWhenProcessCannotBeStarted()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Updater:MainExecutablePath"] = "linkstorage-app.exe"
            })
            .Build();
        var starter = new CapturingProcessStarter { ReturnNull = true };
        var scheduler = new CapturingShutdownScheduler();
        var launcher = new BackupRestartLauncher(configuration, starter, scheduler);

        var exception = Assert.Throws<InvalidOperationException>(() => launcher.Launch());

        Assert.Contains("could not be restarted", exception.Message);
        Assert.Null(scheduler.Delay);
        Assert.NotNull(starter.StartInfo);
        Assert.False(File.Exists(starter.StartInfo!.ArgumentList[1]));
    }

    [Fact]
    public void Launch_WrapsStartFailureAndCleansUpJob()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Updater:MainExecutablePath"] = "linkstorage-app.exe"
            })
            .Build();
        var starter = new ThrowingProcessStarter();
        var scheduler = new CapturingShutdownScheduler();
        var launcher = new BackupRestartLauncher(configuration, starter, scheduler);

        var exception = Assert.Throws<InvalidOperationException>(() => launcher.Launch());

        Assert.Contains("could not be restarted", exception.Message);
        Assert.IsType<IOException>(exception.InnerException);
        Assert.Null(scheduler.Delay);
        Assert.NotNull(starter.StartInfo);
        Assert.False(File.Exists(starter.StartInfo!.ArgumentList[1]));
    }

    [Fact]
    public void TryGetJobPath_RecognizesHelperArgument()
    {
        Assert.True(BackupRestartHelper.TryGetJobPath(
            [BackupRestartHelper.Argument, "job.json"],
            out string jobPath));
        Assert.Equal("job.json", jobPath);
        Assert.False(BackupRestartHelper.TryGetJobPath(["--urls", "job.json"], out _));
        Assert.False(BackupRestartHelper.TryGetJobPath([BackupRestartHelper.Argument], out _));
    }

    [Fact]
    public async Task RunAsync_ReportsMissingOrInvalidJob()
    {
        string missingJob = Path.Combine(Path.GetTempPath(), $"missing-restart-{Guid.NewGuid():N}.json");
        Assert.Equal(2, await BackupRestartHelper.RunAsync(missingJob));

        string invalidJob = BackupRestartHelper.WriteJob(new BackupRestartJob(
            Environment.ProcessId,
            string.Empty,
            string.Empty,
            [],
            100));
        Assert.Equal(2, await BackupRestartHelper.RunAsync(invalidJob));
        Assert.False(File.Exists(invalidJob));
    }

    [Fact]
    public async Task RunAsync_ReturnsFailureWhenApplicationCannotStart()
    {
        string missingExecutable = Path.Combine(
            Path.GetTempPath(),
            $"missing-app-{Guid.NewGuid():N}.exe");
        string jobPath = BackupRestartHelper.WriteJob(new BackupRestartJob(
            int.MaxValue,
            missingExecutable,
            Path.GetTempPath(),
            [],
            100));

        Assert.Equal(1, await BackupRestartHelper.RunAsync(jobPath));
        Assert.False(File.Exists(jobPath));
    }

    [Fact]
    public async Task RunAsync_TimesOutWaitingForParentProcess()
    {
        string executable = Path.Combine(Path.GetTempPath(), $"unused-app-{Guid.NewGuid():N}.exe");
        string jobPath = BackupRestartHelper.WriteJob(new BackupRestartJob(
            Environment.ProcessId,
            executable,
            Path.GetTempPath(),
            [],
            50));

        Assert.Equal(1, await BackupRestartHelper.RunAsync(jobPath));
        Assert.False(File.Exists(jobPath));
    }

    [Fact]
    public async Task SystemBackupDelay_CompletesZeroAndPositiveDelays()
    {
        var delay = new SystemBackupDelay(TimeProvider.System);

        await delay.DelayAsync(TimeSpan.Zero, CancellationToken.None);
        await delay.DelayAsync(TimeSpan.FromMilliseconds(1), CancellationToken.None);
    }

    private sealed class CapturingProcessStarter : IUpdateProcessStarter
    {
        public ProcessStartInfo? StartInfo { get; private set; }

        public bool ReturnNull { get; init; }

        public bool Disposed { get; private set; }

        public IDisposable? Start(ProcessStartInfo startInfo)
        {
            StartInfo = startInfo;
            return ReturnNull ? null : new DisposableFlag(this);
        }

        private sealed class DisposableFlag(CapturingProcessStarter owner) : IDisposable
        {
            public void Dispose() => owner.Disposed = true;
        }
    }

    private sealed class ThrowingProcessStarter : IUpdateProcessStarter
    {
        public ProcessStartInfo? StartInfo { get; private set; }

        public IDisposable? Start(ProcessStartInfo startInfo)
        {
            StartInfo = startInfo;
            throw new IOException("start failed");
        }
    }

    private sealed class CapturingShutdownScheduler : IUpdateShutdownScheduler
    {
        public TimeSpan? Delay { get; private set; }

        public void ScheduleShutdown(TimeSpan delay) => Delay = delay;
    }
}
