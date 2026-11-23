using LinkStorage.Web.Models;
using LinkStorage.Web.Services;

namespace LinkStorage.Web.Endpoints;

public static class TaxonomyEndpoints
{
    public static void MapTaxonomyEndpoints(this IEndpointRouteBuilder app)
    {
        MapNamed<LinkType>(app, "link-types", "link types");
        MapNamed<Tag>(app, "tags", "tags");
        MapNamed<Topic>(app, "topics", "topics");
    }

    private static void MapNamed<T>(IEndpointRouteBuilder app, string route, string tag)
        where T : class, INamedEntity, new()
    {
        var group = app.MapGroup($"/api/{route}").WithTags(tag);

        group.MapGet("", async (NamedEntityService<T> service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(ct)));

        group.MapPost("", async (NamedWriteDto input, NamedEntityService<T> service, CancellationToken ct) =>
            Results.Created($"/api/{route}", await service.CreateAsync(input.Name, ct)));

        group.MapPut("/{id:int}", async (int id, NamedWriteDto input, NamedEntityService<T> service, CancellationToken ct) =>
            Results.Ok(await service.UpdateAsync(id, input.Name, ct)));

        group.MapDelete("/{id:int}", async (int id, NamedEntityService<T> service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        });
    }
}

public sealed record NamedWriteDto(string Name);
