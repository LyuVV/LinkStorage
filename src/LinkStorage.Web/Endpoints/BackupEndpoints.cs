using LinkStorage.Web.Services.Backup;

namespace LinkStorage.Web.Endpoints;

public static class BackupEndpoints
{
    public static RouteGroupBuilder MapBackupEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/backup").WithTags("backup");

        group.MapGet("", (IBackupService backups) => Results.Ok(backups.GetStatus()));

        group.MapPut("/settings", (BackupSettingsInput input, IBackupService backups) =>
            Results.Ok(backups.SaveSettings(input)));

        group.MapPost("/restore", async (IBackupService backups, CancellationToken ct) =>
            Results.Ok(await backups.RestoreLatestAsync(ct)));

        return group;
    }
}
