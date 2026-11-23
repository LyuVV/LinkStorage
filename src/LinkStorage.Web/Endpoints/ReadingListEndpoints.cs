using LinkStorage.Web.Data;
using LinkStorage.Web.Models;
using LinkStorage.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Endpoints;

public static class ReadingListEndpoints
{
    public static RouteGroupBuilder MapReadingListEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reading-lists").WithTags("reading lists");

        group.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var lists = await db.ReadingLists.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct);
            var summaries = new List<ReadingListSummaryDto>(lists.Count);
            foreach (var list in lists)
            {
                summaries.Add(await ToSummaryAsync(db, list, ct));
            }

            return Results.Ok(summaries);
        });

        group.MapGet("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
            Results.Ok(await ToDetailAsync(db, id, ct)));

        group.MapPost("", async (ReadingListWriteDto input, AppDbContext db, CancellationToken ct) =>
        {
            var list = new ReadingList
            {
                Name = RequireName(input.Name),
                Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim()
            };
            db.ReadingLists.Add(list);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/reading-lists/{list.Id}", await ToSummaryAsync(db, list, ct));
        });

        group.MapPut("/{id:int}", async (int id, ReadingListWriteDto input, AppDbContext db, CancellationToken ct) =>
        {
            var list = await db.ReadingLists.FindAsync([id], ct)
                ?? throw new KeyNotFoundException();
            list.Name = RequireName(input.Name);
            list.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            await db.SaveChangesAsync(ct);
            return Results.Ok(await ToSummaryAsync(db, list, ct));
        });

        group.MapDelete("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var list = await db.ReadingLists.FindAsync([id], ct);
            if (list is null)
            {
                return Results.NotFound();
            }

            db.ReadingLists.Remove(list);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapPost("/{id:int}/links", async (int id, AddLinkRequest input, AppDbContext db, CancellationToken ct) =>
        {
            if (!await db.ReadingLists.AnyAsync(x => x.Id == id, ct) ||
                !await db.Links.AnyAsync(x => x.Id == input.LinkId, ct))
            {
                return Results.NotFound();
            }

            if (await db.ReadingListItems.AnyAsync(x => x.ReadingListId == id && x.LinkId == input.LinkId, ct))
            {
                return Results.Conflict(new { error = "Link is already in this list." });
            }

            var nextOrder = await db.ReadingListItems
                .Where(x => x.ReadingListId == id)
                .Select(x => (int?)x.SortOrder)
                .MaxAsync(ct) ?? 0;

            db.ReadingListItems.Add(new ReadingListItem
            {
                ReadingListId = id,
                LinkId = input.LinkId,
                SortOrder = nextOrder + 1,
                AddedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/reading-lists/{id}", await ToDetailAsync(db, id, ct));
        });

        group.MapDelete("/{id:int}/links/{linkId:int}", async (int id, int linkId, AppDbContext db, CancellationToken ct) =>
        {
            var item = await db.ReadingListItems.FindAsync([id, linkId], ct);
            if (item is null)
            {
                return Results.NotFound();
            }

            db.ReadingListItems.Remove(item);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapPatch("/{id:int}/links/{linkId:int}", async (int id, int linkId, SetReadRequest input, AppDbContext db, CancellationToken ct) =>
        {
            var item = await db.ReadingListItems.FindAsync([id, linkId], ct);
            if (item is null)
            {
                return Results.NotFound();
            }

            item.IsRead = input.IsRead;
            item.ReadAt = input.IsRead ? DateTime.UtcNow : null;
            await db.SaveChangesAsync(ct);
            return Results.Ok(await ToDetailAsync(db, id, ct));
        });

        group.MapPost("/{id:int}/read-all", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            if (!await db.ReadingLists.AnyAsync(x => x.Id == id, ct))
            {
                return Results.NotFound();
            }

            var now = DateTime.UtcNow;
            await db.ReadingListItems
                .Where(x => x.ReadingListId == id && !x.IsRead)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.IsRead, true)
                    .SetProperty(x => x.ReadAt, now), ct);

            return Results.Ok(await ToDetailAsync(db, id, ct));
        });

        group.MapPost("/{id:int}/reset", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            if (!await db.ReadingLists.AnyAsync(x => x.Id == id, ct))
            {
                return Results.NotFound();
            }

            await db.ReadingListItems
                .Where(x => x.ReadingListId == id && x.IsRead)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.IsRead, false)
                    .SetProperty(x => x.ReadAt, (DateTime?)null), ct);

            return Results.Ok(await ToDetailAsync(db, id, ct));
        });

        return group;
    }

    private static async Task<ReadingListDto> ToDetailAsync(AppDbContext db, int id, CancellationToken ct)
    {
        var list = await db.ReadingLists.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException();

        var items = await db.ReadingListItems
            .AsNoTracking()
            .Where(x => x.ReadingListId == id)
            .Include(x => x.Link).ThenInclude(x => x.LinkType)
            .Include(x => x.Link).ThenInclude(x => x.Tags)
            .Include(x => x.Link).ThenInclude(x => x.People)
            .Include(x => x.Link).ThenInclude(x => x.Topics)
            .AsSplitQuery()
            .OrderBy(x => x.SortOrder).ThenBy(x => x.AddedAt)
            .ToListAsync(ct);

        var summary = await ToSummaryAsync(db, list, ct);
        return new ReadingListDto(
            summary.Id, summary.Name, summary.Description,
            summary.LinkCount, summary.ReadCount, summary.UnreadCount,
            items.Select(x => new ReadingListItemDto(
                LinkMapper.ToDto(x.Link), x.IsRead, x.ReadAt, x.SortOrder, x.AddedAt)).ToArray());
    }

    private static async Task<ReadingListSummaryDto> ToSummaryAsync(AppDbContext db, ReadingList list, CancellationToken ct)
    {
        var total = await db.ReadingListItems.CountAsync(x => x.ReadingListId == list.Id, ct);
        var read = await db.ReadingListItems.CountAsync(x => x.ReadingListId == list.Id && x.IsRead, ct);
        return new ReadingListSummaryDto(list.Id, list.Name, list.Description, total, read, total - read);
    }

    private static string RequireName(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            throw new BadRequestException("Name is required.");
        }

        return name;
    }
}
