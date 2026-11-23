using LinkStorage.Web.Data;
using LinkStorage.Web.Models;
using LinkStorage.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Endpoints;

public static class LinkEndpoints
{
    public static RouteGroupBuilder MapLinkEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/links").WithTags("links");

        group.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var links = await LoadLinks(db).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
            return Results.Ok(links.Select(x => LinkMapper.ToDto(x)).ToArray());
        });

        group.MapGet("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var link = await LoadLinks(db).FirstOrDefaultAsync(x => x.Id == id, ct);
            return link is null ? Results.NotFound() : Results.Ok(LinkMapper.ToDto(link));
        });

        group.MapPost("", async (LinkWriteDto input, AppDbContext db, CancellationToken ct) =>
        {
            await ValidateAsync(db, input, ct);
            var link = new Link
            {
                Url = input.Url.Trim(),
                Title = input.Title.Trim(),
                Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim(),
                Language = string.IsNullOrWhiteSpace(input.Language) ? null : input.Language.Trim(),
                LinkTypeId = input.LinkTypeId
            };
            await ApplyRelationsAsync(db, link, input, ct);

            db.Links.Add(link);
            await db.SaveChangesAsync(ct);
            await db.Entry(link).Reference(x => x.LinkType).LoadAsync(ct);
            return Results.Created($"/api/links/{link.Id}", LinkMapper.ToDto(link));
        });

        group.MapPut("/{id:int}", async (int id, LinkWriteDto input, AppDbContext db, CancellationToken ct) =>
        {
            var link = await LoadTrackedLinks(db).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new KeyNotFoundException();
            await ValidateAsync(db, input, ct);

            link.Url = input.Url.Trim();
            link.Title = input.Title.Trim();
            link.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            link.Language = string.IsNullOrWhiteSpace(input.Language) ? null : input.Language.Trim();
            link.LinkTypeId = input.LinkTypeId;
            await ApplyRelationsAsync(db, link, input, ct);

            await db.SaveChangesAsync(ct);
            return Results.Ok(LinkMapper.ToDto(link));
        });

        group.MapPost("/{id:int}/image", async (int id, IFormFile image, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            var link = await db.Links.FindAsync([id], ct)
                ?? throw new KeyNotFoundException();
            var path = await files.SaveAsync(image, ct);
            var previous = link.ImagePath;

            try
            {
                link.ImagePath = path;
                await db.SaveChangesAsync(ct);
            }
            catch
            {
                files.Delete(path);
                throw;
            }

            files.Delete(previous);
            return await LinkResponseAsync(db, id, ct);
        }).DisableAntiforgery();

        group.MapPost("/{id:int}/image-url", async (int id, ImageUrlDto input, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            if (!UrlValidator.TryNormalize(input.Url, Link.ImagePathMaxLength, out var url))
            {
                throw new BadRequestException("A valid http(s) image URL is required.");
            }

            var link = await db.Links.FindAsync([id], ct)
                ?? throw new KeyNotFoundException();
            var previous = link.ImagePath;
            link.ImagePath = url;
            await db.SaveChangesAsync(ct);
            files.Delete(previous);
            return await LinkResponseAsync(db, id, ct);
        });

        group.MapDelete("/{id:int}/image", async (int id, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            var link = await db.Links.FindAsync([id], ct)
                ?? throw new KeyNotFoundException();
            var previous = link.ImagePath;
            link.ImagePath = null;
            await db.SaveChangesAsync(ct);
            files.Delete(previous);
            return Results.NoContent();
        });

        group.MapDelete("/{id:int}", async (int id, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            var link = await db.Links.FindAsync([id], ct);
            if (link is null)
            {
                return Results.NotFound();
            }

            db.Links.Remove(link);
            await db.SaveChangesAsync(ct);
            files.Delete(link.ImagePath);
            return Results.NoContent();
        });

        return group;
    }

    private static IQueryable<Link> LoadLinks(AppDbContext db) => LoadTrackedLinks(db).AsNoTracking();

    private static async Task<IResult> LinkResponseAsync(AppDbContext db, int id, CancellationToken ct)
    {
        var link = await LoadLinks(db).FirstOrDefaultAsync(x => x.Id == id, ct);
        return link is null ? Results.NotFound() : Results.Ok(LinkMapper.ToDto(link));
    }

    private static IQueryable<Link> LoadTrackedLinks(AppDbContext db) => db.Links
        .Include(x => x.LinkType)
        .Include(x => x.Tags)
        .Include(x => x.People)
        .Include(x => x.Topics)
        .AsSplitQuery();

    private static async Task ValidateAsync(AppDbContext db, LinkWriteDto input, CancellationToken ct)
    {
        if (!UrlValidator.TryNormalize(input.Url, 2048, out _))
        {
            throw new BadRequestException("A valid http(s) URL is required.");
        }

        if (string.IsNullOrWhiteSpace(input.Title))
        {
            throw new BadRequestException("Title is required.");
        }

        if (!await db.LinkTypes.AnyAsync(x => x.Id == input.LinkTypeId, ct))
        {
            throw new BadRequestException("Unknown link type.");
        }

        var tagIds = (input.TagIds ?? []).Distinct().ToArray();
        var personIds = (input.PersonIds ?? []).Distinct().ToArray();
        var topicIds = (input.TopicIds ?? []).Distinct().ToArray();

        if (tagIds.Length != await db.Tags.CountAsync(x => tagIds.Contains(x.Id), ct) ||
            personIds.Length != await db.People.CountAsync(x => personIds.Contains(x.Id), ct) ||
            topicIds.Length != await db.Topics.CountAsync(x => topicIds.Contains(x.Id), ct))
        {
            throw new BadRequestException("One or more related ids do not exist.");
        }
    }

    private static async Task ApplyRelationsAsync(AppDbContext db, Link link, LinkWriteDto input, CancellationToken ct)
    {
        var tagIds = (input.TagIds ?? []).Distinct().ToArray();
        var personIds = (input.PersonIds ?? []).Distinct().ToArray();
        var topicIds = (input.TopicIds ?? []).Distinct().ToArray();

        link.Tags = await ResolveTagsAsync(db, input, tagIds, ct);
        link.People = await db.People.Where(x => personIds.Contains(x.Id)).ToListAsync(ct);
        link.Topics = await db.Topics.Where(x => topicIds.Contains(x.Id)).ToListAsync(ct);
    }

    private static async Task<List<Tag>> ResolveTagsAsync(
        AppDbContext db,
        LinkWriteDto input,
        int[] tagIds,
        CancellationToken ct)
    {
        var tags = await db.Tags.Where(x => tagIds.Contains(x.Id)).ToListAsync(ct);
        var hashtags = HashtagParser.Parse(input.Title, input.Description);
        if (hashtags.Count == 0)
        {
            return tags;
        }

        var existingTags = await db.Tags.ToListAsync(ct);
        var byKey = new Dictionary<string, Tag>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in existingTags)
        {
            byKey.TryAdd(tag.Name, tag);
        }

        var selected = tags.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in hashtags)
        {
            if (!selected.Add(name))
            {
                continue;
            }

            if (!byKey.TryGetValue(name, out var tag))
            {
                tag = new Tag { Name = name };
                db.Tags.Add(tag);
                byKey[name] = tag;
            }

            tags.Add(tag);
        }

        return tags;
    }
}
