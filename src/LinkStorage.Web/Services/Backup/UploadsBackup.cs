using System.Security.Cryptography;
using System.Text.Json;
using DistributedVault.Engine;

namespace LinkStorage.Web.Services.Backup;

internal static class UploadsBackup
{
    public const string VaultPrefix = "wwwroot/uploads";
    public const string ManifestPath = "wwwroot/uploads.manifest.json";
    private const string PrefixWithSlash = VaultPrefix + "/";

    public static async Task SyncAsync(IVault vault, string uploadsDirectory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(uploadsDirectory);
        var local = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(uploadsDirectory, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relative = Path.GetRelativePath(uploadsDirectory, file).Replace('\\', '/');
            local[relative] = await ComputeHashAsync(file, cancellationToken);
        }

        Dictionary<string, string> manifest = await LoadManifestAsync(vault, cancellationToken);
        foreach (var (relative, hash) in local)
        {
            if (manifest.TryGetValue(relative, out string? previous) &&
                string.Equals(previous, hash, StringComparison.Ordinal))
            {
                continue;
            }

            string path = Path.Combine(uploadsDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, FileOptions.Asynchronous);
            await vault.WriteFileAsync(
                PrefixWithSlash + relative,
                stream,
                new WriteOptions(WritePolicy.Async),
                cancellationToken);
        }

        foreach (string relative in manifest.Keys)
        {
            if (!local.ContainsKey(relative))
            {
                await vault.DeleteAsync(
                    PrefixWithSlash + relative,
                    new DeleteOptions(WritePolicy.Async),
                    cancellationToken);
            }
        }

        if (!ManifestsEqual(manifest, local))
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(
                local,
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
            using var stream = new MemoryStream(data);
            await vault.WriteFileAsync(
                ManifestPath,
                stream,
                new WriteOptions(WritePolicy.Async),
                cancellationToken);
        }
    }

    public static async Task DownloadAsync(
        IVault vault,
        string destinationDirectory,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destinationDirectory);
        await foreach (VaultEntry entry in vault.ListAsync(VaultPrefix, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.IsDirectory || !entry.Path.StartsWith(PrefixWithSlash, StringComparison.Ordinal))
            {
                continue;
            }

            string relative = entry.Path[PrefixWithSlash.Length..];
            if (!IsSafeRelativePath(relative))
            {
                throw new InvalidDataException(
                    $"The backup contains an unsafe upload path '{relative}'.");
            }

            string destination = Path.Combine(
                destinationDirectory,
                relative.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using Stream source = await vault.OpenReadAsync(entry.Path, cancellationToken);
            await using var target = new FileStream(
                destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            await source.CopyToAsync(target, cancellationToken);
        }
    }

    private static bool IsSafeRelativePath(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
        {
            return false;
        }

        string[] segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length > 0 && segments.All(segment =>
            segment is not "." and not ".." &&
            segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static async Task<Dictionary<string, string>> LoadManifestAsync(
        IVault vault,
        CancellationToken cancellationToken)
    {
        try
        {
            await using Stream stream = await vault.OpenReadAsync(ManifestPath, cancellationToken);
            Dictionary<string, string>? parsed = await JsonSerializer.DeserializeAsync<Dictionary<string, string>>(
                stream,
                cancellationToken: cancellationToken);
            return parsed is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(parsed, StringComparer.Ordinal);
        }
        catch (Exception exception) when (exception is FileNotFoundException or JsonException or InvalidDataException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static bool ManifestsEqual(
        Dictionary<string, string> left,
        Dictionary<string, string> right) =>
        left.Count == right.Count &&
        left.All(pair =>
            right.TryGetValue(pair.Key, out string? value) &&
            string.Equals(pair.Value, value, StringComparison.Ordinal));

    private static async Task<string> ComputeHashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, FileOptions.Asynchronous);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}
