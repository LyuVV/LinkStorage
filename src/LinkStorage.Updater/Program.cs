using System.CommandLine;
using System.Diagnostics;
using System.Text.Json;
using AppUp;

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    PropertyNameCaseInsensitive = true
};

var jobArgument = new Argument<string>("jobFile")
{
    Description = "Path to the JSON file describing the downloaded update to install."
};

var rootCommand = new RootCommand("Installs a downloaded LinkStorage update and restarts the web app.")
{
    jobArgument
};

rootCommand.SetAction(async parseResult =>
{
    string jobFilePath = parseResult.GetValue(jobArgument)!;
    return await RunAsync(jobFilePath);
});

return rootCommand.Parse(args).Invoke();

async Task<int> RunAsync(string jobFilePath)
{
    UpdateInstallJob? job;
    try
    {
        string json = await File.ReadAllTextAsync(jobFilePath);
        job = JsonSerializer.Deserialize<UpdateInstallJob>(json, jsonOptions);
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Failed to read update job: {exception.Message}");
        return 2;
    }

    if (job is null
        || string.IsNullOrWhiteSpace(job.FilePath)
        || string.IsNullOrWhiteSpace(job.ApplicationDirectory)
        || string.IsNullOrWhiteSpace(job.MainExecutablePath))
    {
        Console.Error.WriteLine("Update job is missing required paths.");
        return 2;
    }

    var options = new UpdaterOptions
    {
        ApplicationDirectory = job.ApplicationDirectory,
        MainExecutablePath = job.MainExecutablePath,
        AutoRestart = true
    };
    var installer = new WindowsUpdateInstaller(options);
    var asset = new ReleaseAsset(job.AssetName, job.AssetSize, null, null);
    var release = new ReleaseInfo(job.TagName, job.ReleaseName, job.HtmlUrl, null, false, null, [asset]);
    var update = new DownloadedUpdate(release, asset, job.FilePath);

    InstallResult result = await installer.InstallAsync(update, restart: false);
    if (result.Succeeded)
    {
        result = TryStartApplication(job, result);
    }

    await WriteResultAsync(job.ResultPath, result);

    try
    {
        File.Delete(jobFilePath);
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }

    if (!result.Succeeded)
    {
        Console.Error.WriteLine(result.Message);
        return 1;
    }

    Console.WriteLine(result.Message);
    return 0;
}

static InstallResult TryStartApplication(UpdateInstallJob job, InstallResult installResult)
{
    string workingDirectory = !string.IsNullOrWhiteSpace(job.WorkingDirectory)
        && Directory.Exists(job.WorkingDirectory)
        ? job.WorkingDirectory
        : job.ApplicationDirectory;

    var startInfo = new ProcessStartInfo
    {
        FileName = job.MainExecutablePath,
        WorkingDirectory = workingDirectory,
        UseShellExecute = false,
        CreateNoWindow = true
    };

    if (job.Arguments is { Length: > 0 } arguments)
    {
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
    }

    try
    {
        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            return InstallResult.Failed("The update was installed, but the application could not be restarted.");
        }

        return InstallResult.Success($"{installResult.Message} Restarted {Path.GetFileName(job.MainExecutablePath)}.");
    }
    catch (Exception exception)
    {
        return InstallResult.Failed($"The update was installed, but the application could not be restarted: {exception.Message}");
    }
}

static async Task WriteResultAsync(string? resultPath, InstallResult result)
{
    if (string.IsNullOrWhiteSpace(resultPath))
    {
        return;
    }

    try
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        string json = JsonSerializer.Serialize(
            new UpdateInstallResult(result.Succeeded, result.Message, DateTimeOffset.UtcNow),
            options);
        await File.WriteAllTextAsync(resultPath, json);
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
}

sealed record UpdateInstallJob(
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

sealed record UpdateInstallResult(bool Succeeded, string? Message, DateTimeOffset FinishedAt);
