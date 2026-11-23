using LinkStorage.Web.Models;
using LinkStorage.Web.Search;
using LinkStorage.Web.Services;

namespace LinkStorage.Web.Endpoints;

public static class SearchEndpoints
{
    public static RouteGroupBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/search").WithTags("search");

        group.MapGet("", async (
            string? q,
            string? tagIds,
            string? personIds,
            string? linkTypeIds,
            string? topicIds,
            int? readingListId,
            string? readStatus,
            ILinkSearch search,
            CancellationToken ct,
            int page = 1,
            int pageSize = 20) =>
        {
            var status = readStatus?.Trim().ToLowerInvariant();
            if (status is not ("read" or "unread"))
            {
                status = null;
            }

            var query = new SearchQuery(
                q,
                IdListParser.Parse(tagIds),
                IdListParser.Parse(personIds),
                IdListParser.Parse(linkTypeIds),
                IdListParser.Parse(topicIds),
                readingListId,
                status,
                page,
                pageSize);

            return Results.Ok(await search.SearchAsync(query, ct));
        });

        return group;
    }
}
