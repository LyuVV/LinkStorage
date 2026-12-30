using System.Reflection;
using System.Text.Json;
using AppUp;
using AppUp.GitHub;
using LinkStorage.Web.Data;
using LinkStorage.Web.Endpoints;
using LinkStorage.Web.Options;
using LinkStorage.Web.Services;
using LinkStorage.Web.Services.Backup;
using LinkStorage.Web.Services.Updates;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

if (BackupRestartHelper.TryGetJobPath(args, out string restartJobPath))
{
    Environment.ExitCode = await BackupRestartHelper.RunAsync(restartJobPath);
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile("profession-schemas.json", optional: false, reloadOnChange: true);

builder.Services.AddSingleton<BackupSettingsStore>();
builder.Services.AddSingleton<IBackupVaultFactory, DistributedVaultConnectionFactory>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IBackupDelay, SystemBackupDelay>();
builder.Services.AddSingleton<IBackupRestartLauncher, BackupRestartLauncher>();
builder.Services.AddSingleton<IBackupService, BackupService>();
builder.Services.AddSingleton<BackupChangeInterceptor>();

builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default"))
        .AddInterceptors(serviceProvider.GetRequiredService<BackupChangeInterceptor>()));
builder.Services.AddScoped<ILinkSearch, LinkSearch>();
builder.Services.AddScoped<IPersonSearch, PersonSearch>();
builder.Services.AddScoped<IPersonFilter, PersonFilter>();
builder.Services.AddScoped<IPersonValidationService, PersonValidationService>();
builder.Services.AddScoped<PhotoFileStore>();
builder.Services.AddScoped(typeof(NamedEntityService<>));
builder.Services.Configure<UploadOptions>(builder.Configuration.GetSection(UploadOptions.SectionName));
builder.Services.AddOptions<ProfessionSchemas>()
    .Bind(builder.Configuration.GetSection("Professions"));

builder.Services.AddAppUp(builder.Configuration);
// Register before AddAppUpGitHub so private repository assets download through GitHub API URLs.
builder.Services.AddSingleton<IUpdateSourceProvider, LinkStorageGitHubUpdateSourceProvider>();
builder.Services.AddAppUpGitHub(builder.Configuration);
builder.Services.PostConfigure<UpdaterOptions>(options =>
{
    if (string.IsNullOrWhiteSpace(options.CurrentVersion))
    {
        options.CurrentVersion = ResolveAssemblyVersion();
    }
});
builder.Services.AddSingleton<UpdateSettingsStore>();
builder.Services.AddSingleton<IUpdateProcessStarter, UpdateProcessStarter>();
builder.Services.AddSingleton<IUpdateInstallLauncher, UpdateInstallLauncher>();
builder.Services.AddSingleton<IUpdateShutdownScheduler, UpdateShutdownScheduler>();
builder.Services.AddSingleton<UpdateService>();
builder.Services.AddSingleton<IUpdateService>(serviceProvider => serviceProvider.GetRequiredService<UpdateService>());
builder.Services.AddHostedService<UpdateBackgroundService>();

var app = builder.Build();

await app.Services.GetRequiredService<IBackupService>().TryRestoreOnStartupAsync();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
    if (builder.Configuration.GetValue("SeedSampleData", false))
    {
        await DbSeeder.SeedAsync(db);
    }
}

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, message) = exception switch
    {
        BadRequestException ex => (StatusCodes.Status400BadRequest, ex.Message),
        InvalidOperationException ex => (StatusCodes.Status400BadRequest, ex.Message),
        ConflictException ex => (StatusCodes.Status409Conflict, ex.Message),
        KeyNotFoundException => (StatusCodes.Status404NotFound, "Resource not found."),
        DbUpdateException => (StatusCodes.Status409Conflict, "The resource is still in use."),
        _ => (StatusCodes.Status500InternalServerError, "Unexpected error.")
    };

    context.Response.StatusCode = status;
    context.Response.ContentType = "application/json";
    await context.Response.WriteAsJsonAsync(new { error = message }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}));

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapLinkEndpoints();
app.MapPersonEndpoints();
app.MapProfessionEndpoints();
app.MapTaxonomyEndpoints();
app.MapReadingListEndpoints();
app.MapSearchEndpoints();
app.MapHealthEndpoints();
app.MapUpdateEndpoints();
app.MapBackupEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

static string ResolveAssemblyVersion()
{
    Assembly assembly = typeof(Program).Assembly;
    string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    if (!string.IsNullOrWhiteSpace(informational))
    {
        int metadataIndex = informational.IndexOf('+');
        return metadataIndex >= 0 ? informational[..metadataIndex] : informational;
    }

    Version? version = assembly.GetName().Version;
    return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
}

public partial class Program { }
