using LinkStorage.Web.Options;
using Microsoft.Extensions.Options;

namespace LinkStorage.Web.Endpoints;

public static class ProfessionEndpoints
{
    public static RouteGroupBuilder MapProfessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/professions").WithTags("professions");

        group.MapGet("", (IOptionsMonitor<ProfessionSchemas> options) =>
            Results.Ok(options.CurrentValue.ToDictionary(
                x => x.Key,
                x => x.Value.Required,
                StringComparer.OrdinalIgnoreCase)));

        return group;
    }
}
