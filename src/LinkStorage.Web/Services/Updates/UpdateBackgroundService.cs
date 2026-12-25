using LinkStorage.Web.Services.Updates;

namespace LinkStorage.Web.Services.Updates;

public sealed class UpdateBackgroundService : BackgroundService
{
    private static readonly TimeSpan FailureBackoff = TimeSpan.FromMinutes(1);

    private readonly IUpdateService _updates;
    private readonly UpdateSettingsStore _settingsStore;
    private readonly ILogger<UpdateBackgroundService> _logger;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private bool _startupCheckCompleted;

    public UpdateBackgroundService(
        IUpdateService updates,
        UpdateSettingsStore settingsStore,
        ILogger<UpdateBackgroundService> logger)
    {
        _updates = updates;
        _settingsStore = settingsStore;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _settingsStore.Changed += Signal;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                UpdateSettings settings = _settingsStore.Get();
                bool runCheck = false;
                TimeSpan? wait = null;

                if (settings.CheckMode == UpdateCheckModes.Startup)
                {
                    if (!_startupCheckCompleted)
                    {
                        _startupCheckCompleted = true;
                        runCheck = true;
                    }
                }
                else if (settings.CheckMode == UpdateCheckModes.Interval)
                {
                    TimeSpan interval = TimeSpan.FromMinutes(
                        Math.Clamp(settings.CheckIntervalMinutes, UpdateSettings.MinIntervalMinutes, UpdateSettings.MaxIntervalMinutes));
                    DateTimeOffset? lastCheckedAt = _updates.GetStatus().Check.LastCheckedAt;
                    DateTimeOffset due = lastCheckedAt is { } last ? last + interval : DateTimeOffset.UtcNow;
                    DateTimeOffset now = DateTimeOffset.UtcNow;
                    if (due <= now)
                    {
                        runCheck = true;
                    }
                    else
                    {
                        wait = due - now;
                    }
                }

                if (runCheck)
                {
                    try
                    {
                        await _updates.CheckForUpdatesAsync(stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(exception, "Background update check failed.");
                        wait = FailureBackoff;
                    }

                    if (wait is null)
                    {
                        continue;
                    }
                }

                try
                {
                    if (wait is { } delay)
                    {
                        await _wake.WaitAsync(delay, stoppingToken);
                    }
                    else
                    {
                        await _wake.WaitAsync(stoppingToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            _settingsStore.Changed -= Signal;
        }
    }

    private void Signal()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    public override void Dispose()
    {
        _wake.Dispose();
        base.Dispose();
    }
}
