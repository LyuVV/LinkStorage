using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace LinkStorage.Tests;

public sealed class TestAppFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(), $"linkstorage-tests-{Guid.NewGuid():N}.db");
    private readonly string _webRootPath = Path.Combine(
        Path.GetTempPath(), $"linkstorage-webroot-{Guid.NewGuid():N}");
    private readonly string _uploadsPath;

    public TestAppFactory()
    {
        _uploadsPath = Path.Combine(_webRootPath, "uploads");
        Directory.CreateDirectory(_uploadsPath);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Production);
        builder.UseWebRoot(_webRootPath);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = $"Data Source={_databasePath};Pooling=False",
                ["SeedSampleData"] = "false",
                ["Uploads:Directory"] = _uploadsPath
            }));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            base.Dispose(disposing);

            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                File.Delete(_databasePath + suffix);
            }

            if (Directory.Exists(_webRootPath))
            {
                Directory.Delete(_webRootPath, recursive: true);
            }
        }
        else
        {
            base.Dispose(disposing);
        }
    }
}
