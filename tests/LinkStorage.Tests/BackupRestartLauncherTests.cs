using System.Diagnostics;
using LinkStorage.Web.Services.Backup;
using LinkStorage.Web.Services.Updates;
using Microsoft.Extensions.Configuration;

namespace LinkStorage.Tests;

public class BackupRestartLauncherTests
{
    [Fact]
    public void Launch_StartsApplicationWithSameArgumentsAndSchedulesShutdown()
    {
        string executable = Path.Combine(Path.GetTempPath(), $"linkstorage-app-{Guid.NewGuid():N}.exe");
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Updater:ApplicationDirectory"] = Path.GetTempPath(),
                ["Updater:MainExecutablePath"] = executable,
                ["Backup:RestartDelayMilliseconds"] = "250"
            })
            .Build();
        var starter = new CapturingProcessStarter();
        var scheduler = new CapturingShutdownScheduler();
        var launcher = new BackupRestartLauncher(configuration, starter, scheduler);

        launcher.Launch();

        Assert.NotNull(starter.StartInfo);
        Assert.Equal(executable, starter.StartInfo!.FileName);
        Assert.Equal(Environment.CurrentDirectory, starter.StartInfo.WorkingDirectory);
        Assert.False(starter.StartInfo.UseShellExecute);
        Assert.True(starter.StartInfo.CreateNoWindow);
        Assert.Equal(Environment.GetCommandLineArgs().Skip(1), starter.StartInfo.ArgumentList);
        Assert.True(starter.Disposed);
        Assert.Equal(TimeSpan.FromMilliseconds(250), scheduler.Delay);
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

    private sealed class CapturingShutdownScheduler : IUpdateShutdownScheduler
    {
        public TimeSpan? Delay { get; private set; }

        public void ScheduleShutdown(TimeSpan delay) => Delay = delay;
    }
}
