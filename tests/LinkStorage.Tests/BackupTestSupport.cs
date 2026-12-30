using System.Collections.Concurrent;
using DistributedVault.Core;
using DistributedVault.Engine;
using DistributedVault.Providers.InMemory;
using LinkStorage.Web.Services.Backup;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinkStorage.Tests;

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _messages = new();

    public IReadOnlyList<string> Messages => _messages.ToArray();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(_messages);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            string message = formatter(state, exception);
            if (!string.IsNullOrEmpty(message))
            {
                messages.Enqueue(message);
            }

            if (exception is not null)
            {
                messages.Enqueue(exception.ToString());
            }
        }
    }
}

public sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly object _sync = new();
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _now;
        }
    }

    public void Advance(TimeSpan delta)
    {
        lock (_sync)
        {
            _now += delta;
        }
    }
}

public sealed class AutoAdvanceBackupDelay(FakeTimeProvider clock) : IBackupDelay
{
    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay > TimeSpan.Zero)
        {
            clock.Advance(delay);
        }

        return Task.CompletedTask;
    }
}

public sealed class ManualBackupDelay(FakeTimeProvider clock) : IBackupDelay
{
    private readonly object _sync = new();
    private readonly List<(TimeSpan Delay, TaskCompletionSource Completion)> _requests = [];

    public int RequestCount
    {
        get
        {
            lock (_sync)
            {
                return _requests.Count;
            }
        }
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            _requests.Add((delay, completion));
        }

        return completion.Task.WaitAsync(cancellationToken);
    }

    public TimeSpan RequestedDelay(int index)
    {
        lock (_sync)
        {
            return _requests[index].Delay;
        }
    }

    public async Task<TimeSpan> WaitForRequestAsync(int index, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            lock (_sync)
            {
                if (_requests.Count > index)
                {
                    return _requests[index].Delay;
                }
            }

            await Task.Delay(5, cancellationToken);
        }
    }

    public void Complete(int index)
    {
        TaskCompletionSource completion;
        TimeSpan delay;
        lock (_sync)
        {
            (delay, completion) = _requests[index];
        }

        clock.Advance(delay);
        completion.TrySetResult();
    }
}

public sealed class TestVaultHarness
{
    private readonly Dictionary<string, InMemoryStorageProvider> _providers = new(StringComparer.OrdinalIgnoreCase)
    {
        [BackupProviderCatalog.GitHub] = new InMemoryStorageProvider { Id = BackupProviderCatalog.GitHub },
        [BackupProviderCatalog.Yandex] = new InMemoryStorageProvider { Id = BackupProviderCatalog.Yandex }
    };

    public IReadOnlyDictionary<string, IStorageProvider> ProviderOverrides =>
        _providers.ToDictionary(
            pair => pair.Key,
            pair => (IStorageProvider)pair.Value,
            StringComparer.OrdinalIgnoreCase);

    public InMemoryStorageProvider Provider(string id) => _providers[id];

    public void Register(
        IServiceCollection services,
        bool recording = false,
        Action<RecordingVaultFactory>? onRecording = null,
        Func<IBackupVaultFactory, IBackupVaultFactory>? wrap = null)
    {
        services.RemoveAll<IBackupVaultFactory>();
        services.AddSingleton<IBackupVaultFactory>(serviceProvider =>
        {
            IBackupVaultFactory factory = new DistributedVaultConnectionFactory(
                serviceProvider.GetRequiredService<IWebHostEnvironment>(),
                serviceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>(),
                ProviderOverrides);
            if (recording)
            {
                var recorder = new RecordingVaultFactory(factory);
                onRecording?.Invoke(recorder);
                factory = recorder;
            }

            return wrap is null ? factory : wrap(factory);
        });
    }
}

public sealed class FakeBackupRestartLauncher : IBackupRestartLauncher
{
    public int LaunchCount { get; private set; }

    public Exception? Failure { get; set; }

    public void Launch()
    {
        LaunchCount++;
        if (Failure is not null)
        {
            throw Failure;
        }
    }
}

public sealed class BackupTestContext : IDisposable
{
    public BackupTestContext(TestVaultHarness? harness = null)
    {
        Harness = harness ?? new TestVaultHarness();
        Directory.CreateDirectory(WorkingDirectory);
    }

    public string WorkingDirectory { get; } =
        Path.Combine(Path.GetTempPath(), $"linkstorage-backup-{Guid.NewGuid():N}");

    public TestVaultHarness Harness { get; }

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

    public static string ValidKey => Convert.ToBase64String(Enumerable.Repeat((byte)11, 32).ToArray());

    public BackupSettings CreateSettings(
        int copies = 1,
        int throttleIntervalMinutes = 10,
        bool enabled = true,
        string? encryptionKey = null) =>
        CreateSettings(WorkingDirectory, copies, throttleIntervalMinutes, enabled, encryptionKey);

    public RecordingVaultFactory? Recorder { get; private set; }

    public Func<IBackupVaultFactory, IBackupVaultFactory>? WrapFactory { get; set; }

    public Action<IServiceCollection> ConfigureServices(
        IBackupDelay delay,
        IBackupRestartLauncher? launcher = null,
        bool recording = false)
    {
        return services =>
        {
            Harness.Register(services, recording, recorder => Recorder = recorder, WrapFactory);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<IBackupDelay>();
            services.AddSingleton(delay);
            if (launcher is not null)
            {
                services.RemoveAll<IBackupRestartLauncher>();
                services.AddSingleton(launcher);
            }
        };
    }

    public BackupSettings CreateSettings(
        string workingDirectory,
        int copies = 1,
        int throttleIntervalMinutes = 10,
        bool enabled = true,
        string? encryptionKey = null)
    {
        var providers = BackupProviderCatalog.CreateDefaults();
        BackupProviderSettings github = providers[0] with
        {
            Enabled = enabled,
            Root = "vault",
            Token = "gh-token-secret",
            Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Owner"] = "test-owner",
                ["Repo"] = "test-repo",
                ["Branch"] = "main"
            }
        };
        return new BackupSettings
        {
            Copies = copies,
            ThrottleIntervalMinutes = throttleIntervalMinutes,
            VaultId = "test-vault",
            StatePath = Path.Combine(workingDirectory, "vault", "state.json"),
            PendingWritesPath = Path.Combine(workingDirectory, "vault", "pending.json"),
            StagingPath = Path.Combine(workingDirectory, "vault", "staging"),
            EncryptionKey = encryptionKey ?? ValidKey,
            Providers = [github, providers[1]]
        };
    }

    public static object SettingsPayload(BackupSettings settings) => new
    {
        copies = settings.Copies,
        throttleIntervalMinutes = settings.ThrottleIntervalMinutes,
        vaultId = settings.VaultId,
        statePath = settings.StatePath,
        pendingWritesPath = settings.PendingWritesPath,
        stagingPath = settings.StagingPath,
        encryptionKey = settings.EncryptionKey,
        encryptionPassphrase = settings.EncryptionPassphrase,
        encryptionSalt = settings.EncryptionSalt,
        providers = settings.Providers.Select(provider => new
        {
            id = provider.Id,
            enabled = provider.Enabled,
            root = provider.Root,
            token = provider.Token,
            settings = provider.Settings
        }).ToArray()
    };

    public static async Task SeedVaultAsync(
        BackupSettings settings,
        TestVaultHarness harness,
        string contentRoot,
        byte[]? databaseBytes,
        IReadOnlyDictionary<string, byte[]>? uploads = null)
    {
        var factory = new DistributedVaultConnectionFactory(
            new TestWebHostEnvironment(contentRoot),
            NullLoggerFactory.Instance,
            harness.ProviderOverrides);
        await using IBackupVaultConnection connection = await factory.ConnectAsync(settings);
        if (databaseBytes is not null)
        {
            using var databaseStream = new MemoryStream(databaseBytes);
            await connection.Vault.WriteFileAsync(
                "linkstorage.db",
                databaseStream,
                new WriteOptions(WritePolicy.All));
        }

        if (uploads is not null)
        {
            foreach (var (relative, bytes) in uploads)
            {
                using var uploadStream = new MemoryStream(bytes);
                await connection.Vault.WriteFileAsync(
                    "wwwroot/uploads/" + relative,
                    uploadStream,
                    new WriteOptions(WritePolicy.All));
            }
        }

        await connection.Vault.FlushAsync(TimeSpan.FromSeconds(30));
    }

    public static async Task<Dictionary<string, byte[]>> ReadVaultAsync(
        BackupSettings settings,
        TestVaultHarness harness,
        string contentRoot)
    {
        var factory = new DistributedVaultConnectionFactory(
            new TestWebHostEnvironment(contentRoot),
            NullLoggerFactory.Instance,
            harness.ProviderOverrides);
        await using IBackupVaultConnection connection = await factory.ConnectAsync(settings);
        await connection.Vault.SyncAsync();
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        await foreach (VaultEntry entry in connection.Vault.ListAsync())
        {
            if (entry.IsDirectory)
            {
                continue;
            }

            await using Stream stream = await connection.Vault.OpenReadAsync(entry.Path);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            result[entry.Path] = buffer.ToArray();
        }

        return result;
    }

    public void Dispose()
    {
        if (Directory.Exists(WorkingDirectory))
        {
            Directory.Delete(WorkingDirectory, recursive: true);
        }
    }
}

public sealed class SwitchableVaultFactory(IBackupVaultFactory inner) : IBackupVaultFactory
{
    public bool Fail { get; set; }

    public string Message { get; set; } = "vault unavailable";

    public Task<IBackupVaultConnection> ConnectAsync(
        BackupSettings settings,
        CancellationToken cancellationToken = default) =>
        Fail
            ? throw new InvalidOperationException(Message)
            : inner.ConnectAsync(settings, cancellationToken);
}

public sealed class RecordingVaultFactory(IBackupVaultFactory inner) : IBackupVaultFactory
{
    private readonly object _sync = new();
    private readonly List<string> _written = [];
    private readonly List<string> _deleted = [];

    public IReadOnlyList<string> Written
    {
        get
        {
            lock (_sync)
            {
                return _written.ToArray();
            }
        }
    }

    public IReadOnlyList<string> Deleted
    {
        get
        {
            lock (_sync)
            {
                return _deleted.ToArray();
            }
        }
    }

    public async Task<IBackupVaultConnection> ConnectAsync(
        BackupSettings settings,
        CancellationToken cancellationToken = default)
    {
        IBackupVaultConnection connection = await inner.ConnectAsync(settings, cancellationToken);
        return new RecordingConnection(connection, this);
    }

    internal void RecordWrite(string path)
    {
        lock (_sync)
        {
            _written.Add(path);
        }
    }

    internal void RecordDelete(string path)
    {
        lock (_sync)
        {
            _deleted.Add(path);
        }
    }

    private sealed class RecordingConnection(IBackupVaultConnection inner, RecordingVaultFactory owner)
        : IBackupVaultConnection
    {
        public IVault Vault { get; } = new RecordingVault(inner.Vault, owner);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class RecordingVault(IVault inner, RecordingVaultFactory owner) : IVault
    {
        public event EventHandler<VaultChangedEventArgs>? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public event EventHandler<VaultIssueEventArgs>? IssueDetected
        {
            add => inner.IssueDetected += value;
            remove => inner.IssueDetected -= value;
        }

        public ValueTask WriteFileAsync(
            string path,
            Stream content,
            WriteOptions? options = null,
            CancellationToken ct = default)
        {
            owner.RecordWrite(path);
            return inner.WriteFileAsync(path, content, options, ct);
        }

        public ValueTask<Stream> OpenReadAsync(string path, CancellationToken ct = default) =>
            inner.OpenReadAsync(path, ct);

        public ValueTask DeleteAsync(string path, DeleteOptions? options = null, CancellationToken ct = default)
        {
            owner.RecordDelete(path);
            return inner.DeleteAsync(path, options, ct);
        }

        public ValueTask CreateDirectoryAsync(string path, CancellationToken ct = default) =>
            inner.CreateDirectoryAsync(path, ct);

        public IAsyncEnumerable<VaultEntry> ListAsync(string path = "", CancellationToken ct = default) =>
            inner.ListAsync(path, ct);

        public ValueTask SyncAsync(CancellationToken ct = default) => inner.SyncAsync(ct);

        public ValueTask RepairAsync(CancellationToken ct = default) => inner.RepairAsync(ct);

        public ValueTask FlushAsync(TimeSpan? timeout = null, CancellationToken ct = default) =>
            inner.FlushAsync(timeout, ct);

        public ValueTask RetryPendingAsync(CancellationToken ct = default) => inner.RetryPendingAsync(ct);

        public ValueTask<VaultStatus> GetStatusAsync(CancellationToken ct = default) => inner.GetStatusAsync(ct);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class TestWebHostEnvironment(string contentRoot) : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "LinkStorage.Tests";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = contentRoot;
    public string EnvironmentName { get; set; } = Environments.Production;
    public string ContentRootPath { get; set; } = contentRoot;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
