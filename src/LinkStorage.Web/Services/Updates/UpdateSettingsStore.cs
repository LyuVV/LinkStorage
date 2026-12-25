using System.Text.Json;
using LinkStorage.Web.Services;

namespace LinkStorage.Web.Services.Updates;

public sealed class UpdateSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly object _sync = new();
    private readonly string _filePath;
    private readonly string _contentRootPath;
    private UpdateSettings? _current;

    public UpdateSettingsStore(IWebHostEnvironment environment, IConfiguration configuration)
    {
        _contentRootPath = environment.ContentRootPath;
        string? configured = configuration["UpdateSettings:FilePath"];
        _filePath = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(_contentRootPath, "update-settings.json")
            : Path.GetFullPath(configured, _contentRootPath);
    }

    public string FilePath => _filePath;

    public string DefaultDownloadFolder => Path.Combine(Path.GetTempPath(), "LinkStorage", "Updates");

    public event Action? Changed;

    public UpdateSettings Get()
    {
        lock (_sync)
        {
            if (_current is null)
            {
                _current = LoadLocked();
            }

            return _current;
        }
    }

    public UpdateSettings Save(UpdateSettingsInput input)
    {
        UpdateSettings settings = Validate(input);

        lock (_sync)
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporaryPath, _filePath, overwrite: true);
            _current = settings;
        }

        Changed?.Invoke();
        return settings;
    }

    public string ResolveDownloadFolder(string? configuredFolder)
    {
        string folder = string.IsNullOrWhiteSpace(configuredFolder) ? DefaultDownloadFolder : configuredFolder.Trim();
        return Path.GetFullPath(folder, _contentRootPath);
    }

    private UpdateSettings Validate(UpdateSettingsInput input)
    {
        if (!UpdateCheckModes.TryNormalize(input.CheckMode, out string mode))
        {
            throw new BadRequestException("checkMode must be one of: manual, startup, interval.");
        }

        int interval = input.CheckIntervalMinutes ?? UpdateSettings.DefaultIntervalMinutes;
        if (interval < UpdateSettings.MinIntervalMinutes || interval > UpdateSettings.MaxIntervalMinutes)
        {
            throw new BadRequestException(
                $"checkIntervalMinutes must be between {UpdateSettings.MinIntervalMinutes} and {UpdateSettings.MaxIntervalMinutes}.");
        }

        string folder = (input.DownloadFolder ?? string.Empty).Trim();
        if (folder.Length > 0)
        {
            try
            {
                _ = Path.GetFullPath(folder, _contentRootPath);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new BadRequestException("downloadFolder is not a valid path.");
            }
        }

        return new UpdateSettings
        {
            CheckMode = mode,
            CheckIntervalMinutes = interval,
            NotificationsEnabled = input.NotificationsEnabled ?? false,
            DownloadFolder = folder
        };
    }

    private UpdateSettings LoadLocked()
    {
        if (!File.Exists(_filePath))
        {
            return new UpdateSettings();
        }

        try
        {
            UpdateSettings? stored = JsonSerializer.Deserialize<UpdateSettings>(
                File.ReadAllText(_filePath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (stored is null)
            {
                return new UpdateSettings();
            }

            string mode = UpdateCheckModes.TryNormalize(stored.CheckMode, out string normalized)
                ? normalized
                : UpdateCheckModes.Startup;
            int interval = Math.Clamp(
                stored.CheckIntervalMinutes,
                UpdateSettings.MinIntervalMinutes,
                UpdateSettings.MaxIntervalMinutes);
            return stored with
            {
                CheckMode = mode,
                CheckIntervalMinutes = interval,
                DownloadFolder = (stored.DownloadFolder ?? string.Empty).Trim()
            };
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return new UpdateSettings();
        }
    }
}
