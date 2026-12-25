namespace LinkStorage.Web.Endpoints;

public static class HealthEndpoints
{
    public static RouteGroupBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/health").WithTags("health");

        group.MapGet("", () => Results.Ok(new { status = "ok" }));

        return group;
    }
}
