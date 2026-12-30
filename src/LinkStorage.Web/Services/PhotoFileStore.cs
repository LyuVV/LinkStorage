using LinkStorage.Web.Options;
using LinkStorage.Web.Services.Backup;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;

namespace LinkStorage.Web.Services;

public sealed class PhotoFileStore(
    IOptions<UploadOptions> options,
    IWebHostEnvironment environment,
    IBackupService backups)
{
    private const string UrlPrefix = "/uploads/";
    private readonly UploadOptions _options = options.Value;

    public async Task<string> SaveAsync(IFormFile file, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!_options.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Unsupported image type.");
        }

        if (file.Length is 0 || file.Length > _options.MaxBytes)
        {
            throw new InvalidOperationException("Image must be between 1 byte and the configured maximum size.");
        }

        var directory = Path.Combine(environment.ContentRootPath, _options.Directory);
        Directory.CreateDirectory(directory);

        var filename = $"{Guid.NewGuid():N}{extension}";
        var fullPath = Path.Combine(directory, filename);
        await using var stream = File.Create(fullPath);
        await file.CopyToAsync(stream, cancellationToken);
        backups.NotifyChanged();
        return UrlPrefix + filename;
    }

    public void Delete(string? storedPath)
    {
        if (string.IsNullOrEmpty(storedPath) || !storedPath.StartsWith(UrlPrefix, StringComparison.Ordinal))
        {
            return;
        }

        var filename = storedPath[UrlPrefix.Length..];
        if (filename.Contains('/') || filename.Contains('\\') || filename.Contains("..", StringComparison.Ordinal))
        {
            return;
        }

        var fullPath = Path.Combine(environment.ContentRootPath, _options.Directory, filename);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
            backups.NotifyChanged();
        }
    }
}
