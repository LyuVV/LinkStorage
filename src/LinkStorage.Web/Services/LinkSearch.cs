using System.Data;
using LinkStorage.Web.Data;
using LinkStorage.Web.Models;
using LinkStorage.Web.Search;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Services;

public interface ILinkSearch
{
    Task<PagedResult<LinkDto>> SearchAsync(SearchQuery query, CancellationToken cancellationToken);
}

public sealed class LinkSearch(AppDbContext db) : ILinkSearch
{
    private const string ScoreSql = """
        SELECT rowid, -bm25(LinkSearch, 5.0, 1.0) AS score
        FROM LinkSearch
        WHERE LinkSearch MATCH $query
        ORDER BY bm25(LinkSearch, 5.0, 1.0)
        """;

    public async Task<PagedResult<LinkDto>> SearchAsync(SearchQuery query, CancellationToken cancellationToken)
    {
        var match = FtsQueryBuilder.Build(query.Q);
        var hasText = match.Length > 0;
        var scores = hasText ? await GetScoresAsync(match, cancellationToken) : new Dictionary<int, double>();
        var matchedIds = scores.Keys.ToArray();

        var tagIds = query.TagIds;
        var personIds = query.PersonIds;
        var linkTypeIds = query.LinkTypeIds;
        var topicIds = query.TopicIds;

        IQueryable<Link> links = db.Links
            .AsNoTracking()
            .Include(x => x.LinkType)
            .Include(x => x.Tags)
            .Include(x => x.People)
            .Include(x => x.Topics)
            .AsSplitQuery();

        if (hasText)
        {
            links = links.Where(x => matchedIds.Contains(x.Id));
        }

        if (tagIds.Length > 0)
        {
            links = links.Where(x => x.Tags.Count(t => tagIds.Contains(t.Id)) == tagIds.Length);
        }

        if (personIds.Length > 0)
        {
            links = links.Where(x => x.People.Any(p => personIds.Contains(p.Id)));
        }

        if (linkTypeIds.Length > 0)
        {
            links = links.Where(x => linkTypeIds.Contains(x.LinkTypeId));
        }

        if (topicIds.Length > 0)
        {
            links = links.Where(x => x.Topics.Any(t => topicIds.Contains(t.Id)));
        }

        if (query.ReadingListId is { } listId)
        {
            var status = query.ReadStatus?.ToLowerInvariant();
            links = status switch
            {
                "read" => links.Where(x => x.ReadingListItems.Any(i => i.ReadingListId == listId && i.IsRead)),
                "unread" => links.Where(x => x.ReadingListItems.Any(i => i.ReadingListId == listId && !i.IsRead)),
                _ => links.Where(x => x.ReadingListItems.Any(i => i.ReadingListId == listId))
            };
        }

        var found = await links.ToListAsync(cancellationToken);
        var ordered = hasText
            ? found.OrderByDescending(x => scores[x.Id]).ThenByDescending(x => x.CreatedAt)
            : found.OrderByDescending(x => x.CreatedAt);

        var total = ordered.Count();
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var items = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => LinkMapper.ToDto(x, hasText ? scores[x.Id] : null))
            .ToArray();

        return new PagedResult<LinkDto>(items, total, page, pageSize);
    }

    private async Task<Dictionary<int, double>> GetScoresAsync(string match, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = ScoreSql;
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$query";
            parameter.Value = match;
            command.Parameters.Add(parameter);

            var result = new Dictionary<int, double>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                result[reader.GetInt32(0)] = reader.GetDouble(1);
            }

            return result;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}
