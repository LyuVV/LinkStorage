using LinkStorage.Web.Services.Updates;

namespace LinkStorage.Web.Endpoints;

public static class UpdateEndpoints
{
    public static RouteGroupBuilder MapUpdateEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/updates").WithTags("updates");

        group.MapGet("", (IUpdateService updates) => Results.Ok(updates.GetStatus()));

        group.MapPut("/settings", (UpdateSettingsInput input, IUpdateService updates) =>
            Results.Ok(updates.SaveSettings(input)));

        group.MapPost("/check", async (IUpdateService updates, CancellationToken ct) =>
            Results.Ok(await updates.CheckForUpdatesAsync(ct)));

        group.MapPost("/download", async (IUpdateService updates, CancellationToken ct) =>
            Results.Ok(await updates.DownloadUpdateAsync(ct)));

        group.MapPost("/install", async (IUpdateService updates, CancellationToken ct) =>
            Results.Ok(await updates.InstallUpdateAsync(ct)));

        return group;
    }
}
