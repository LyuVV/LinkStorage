namespace LinkStorage.Web.Services.Updates;

internal static class AppExecutablePaths
{
    public static string ResolveApplicationDirectory(IConfiguration configuration)
    {
        string? configured = configuration["Updater:ApplicationDirectory"];
        return string.IsNullOrWhiteSpace(configured)
            ? Path.GetFullPath(AppContext.BaseDirectory)
            : Path.GetFullPath(configured);
    }

    public static string ResolveMainExecutablePath(IConfiguration configuration, string applicationDirectory)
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
}
