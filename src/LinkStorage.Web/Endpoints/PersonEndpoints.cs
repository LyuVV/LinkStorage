using System.Text.Json;
using LinkStorage.Web.Data;
using LinkStorage.Web.Models;
using LinkStorage.Web.Search;
using LinkStorage.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Endpoints;

public static class PersonEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static RouteGroupBuilder MapPersonEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/people").WithTags("people");

        group.MapGet("", async (
            string? q,
            string? lastName,
            string? firstName,
            string? middleName,
            string? birthPlace,
            string? nationality,
            string? citizenship,
            string? gender,
            string? birthDateFrom,
            string? birthDateTo,
            string? tagIds,
            string? filters,
            string? profession,
            string? attr,
            string? value,
            double? min,
            double? max,
            IPersonFilter filter,
            CancellationToken ct) =>
        {
            var people = await filter.Apply(BuildFilter(
                    q, lastName, firstName, middleName, birthPlace, nationality, citizenship, gender,
                    birthDateFrom, birthDateTo, tagIds, filters, profession, attr, value, min, max))
                .OrderBy(x => x.LastName).ThenBy(x => x.FirstName).ToListAsync(ct);
            return Results.Ok(people.Select(PersonMapper.ToDto).ToArray());
        });

        group.MapGet("/search", async (
            string? q,
            string? lastName,
            string? firstName,
            string? middleName,
            string? birthPlace,
            string? nationality,
            string? citizenship,
            string? gender,
            string? birthDateFrom,
            string? birthDateTo,
            string? tagIds,
            string? filters,
            string? profession,
            string? attr,
            string? value,
            double? min,
            double? max,
            IPersonSearch search,
            CancellationToken ct,
            int page = 1,
            int pageSize = 20) =>
        {
            var query = new PersonQuery(BuildFilter(
                q, lastName, firstName, middleName, birthPlace, nationality, citizenship, gender,
                birthDateFrom, birthDateTo, tagIds, filters, profession, attr, value, min, max), page, pageSize);
            return Results.Ok(await search.SearchAsync(query, ct));
        });

        group.MapGet("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var person = await LoadPeople(db).FirstOrDefaultAsync(x => x.Id == id, ct);
            return person is null ? Results.NotFound() : Results.Ok(PersonMapper.ToDto(person));
        });

        group.MapGet("/{id:int}/links", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            if (!await db.People.AnyAsync(x => x.Id == id, ct))
            {
                return Results.NotFound();
            }

            var links = await db.Links
                .AsNoTracking()
                .Include(x => x.LinkType)
                .Include(x => x.Tags)
                .Include(x => x.People)
                .Include(x => x.Topics)
                .AsSplitQuery()
                .Where(x => x.People.Any(p => p.Id == id))
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync(ct);

            return Results.Ok(links.Select(x => LinkMapper.ToDto(x)).ToArray());
        });

        group.MapPost("", async (
            PersonWriteDto input,
            AppDbContext db,
            IPersonValidationService validation,
            CancellationToken ct) =>
        {
            validation.Validate(input, input.Professions);
            await ValidateTagsAsync(db, input.TagIds, ct);

            var person = new Person { Tags = await LoadTagsAsync(db, input.TagIds, ct) };
            ApplyFields(person, input);
            ApplyProfessions(person, input.Professions, merge: false);

            db.People.Add(person);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/people/{person.Id}", PersonMapper.ToDto(person));
        });

        group.MapPut("/{id:int}", async (
            int id,
            PersonWriteDto input,
            AppDbContext db,
            IPersonValidationService validation,
            CancellationToken ct) =>
        {
            var person = await LoadTrackedPeople(db).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new KeyNotFoundException();
            validation.Validate(input, input.Professions);
            await ValidateTagsAsync(db, input.TagIds, ct);

            ApplyFields(person, input);
            ApplyProfessions(person, input.Professions, merge: false);
            person.Tags = await LoadTagsAsync(db, input.TagIds, ct);

            await db.SaveChangesAsync(ct);
            return Results.Ok(PersonMapper.ToDto(person));
        });

        group.MapPost("/{id:int}/photo", async (int id, IFormFile photo, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            var person = await db.People.FindAsync([id], ct)
                ?? throw new KeyNotFoundException();
            var path = await files.SaveAsync(photo, ct);
            var previous = person.PhotoPath;

            try
            {
                person.PhotoPath = path;
                await db.SaveChangesAsync(ct);
            }
            catch
            {
                files.Delete(path);
                throw;
            }

            files.Delete(previous);
            return Results.Ok(PersonMapper.ToDto(person));
        }).DisableAntiforgery();

        group.MapPost("/{id:int}/photo-url", async (int id, AvatarUrlDto input, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            if (!UrlValidator.TryNormalize(input.Url, Person.PhotoPathMaxLength, out var url))
            {
                throw new BadRequestException("A valid http(s) avatar URL is required.");
            }

            var person = await db.People.FindAsync([id], ct)
                ?? throw new KeyNotFoundException();
            var previous = person.PhotoPath;
            person.PhotoPath = url;
            await db.SaveChangesAsync(ct);
            files.Delete(previous);
            return Results.Ok(PersonMapper.ToDto(person));
        });

        group.MapDelete("/{id:int}/photo", async (int id, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            var person = await db.People.FindAsync([id], ct)
                ?? throw new KeyNotFoundException();
            var previous = person.PhotoPath;
            person.PhotoPath = null;
            await db.SaveChangesAsync(ct);
            files.Delete(previous);
            return Results.NoContent();
        });

        group.MapDelete("/{id:int}", async (int id, AppDbContext db, PhotoFileStore files, CancellationToken ct) =>
        {
            var person = await db.People.FindAsync([id], ct);
            if (person is null)
            {
                return Results.NotFound();
            }

            db.People.Remove(person);
            await db.SaveChangesAsync(ct);
            files.Delete(person.PhotoPath);
            return Results.NoContent();
        });

        app.MapPost("/api/import/people", ImportPeople).WithTags("import");

        return group;
    }

    private static async Task<IResult> ImportPeople(
        HttpRequest request,
        AppDbContext db,
        IPersonValidationService validation,
        CancellationToken ct)
    {
        using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
        var items = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement.Deserialize<List<PersonImportDto>>(JsonOptions) ?? []
            : [document.RootElement.Deserialize<PersonImportDto>(JsonOptions)
                ?? throw new BadRequestException("A person object is required.")];

        var created = 0;
        var updated = 0;

        foreach (var item in items)
        {
            validation.Validate(item, item.Professions);
            await ValidateTagsAsync(db, item.TagIds, ct);

            var existing = await FindExisting(db, item, ct);
            if (existing is null)
            {
                var person = new Person { Tags = await LoadTagsAsync(db, item.TagIds, ct) };
                ApplyFields(person, item);
                ApplyProfessions(person, item.Professions, merge: false);
                db.People.Add(person);
                created++;
            }
            else
            {
                ApplyFields(existing, item);
                ApplyProfessions(existing, item.Professions, merge: true);
                existing.Tags = await LoadTagsAsync(db, item.TagIds, ct);
                updated++;
            }
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new { created, updated, total = created + updated });
    }

    private static async Task<Person?> FindExisting(AppDbContext db, PersonImportDto input, CancellationToken ct)
    {
        var lastName = input.LastName.Trim().ToUpperInvariant();
        var firstName = input.FirstName.Trim().ToUpperInvariant();
        return await db.People.FirstOrDefaultAsync(x =>
            x.LastName.ToUpper() == lastName &&
            x.FirstName.ToUpper() == firstName &&
            x.BirthDate == input.BirthDate, ct);
    }

    private static IQueryable<Person> LoadPeople(AppDbContext db) => LoadTrackedPeople(db).AsNoTracking();

    private static IQueryable<Person> LoadTrackedPeople(AppDbContext db) => db.People.Include(x => x.Tags);

    private static PersonFilterQuery BuildFilter(
        string? q,
        string? lastName,
        string? firstName,
        string? middleName,
        string? birthPlace,
        string? nationality,
        string? citizenship,
        string? gender,
        string? birthDateFrom,
        string? birthDateTo,
        string? tagIds,
        string? filters,
        string? profession,
        string? attr,
        string? value,
        double? min,
        double? max) => new(
            q,
            lastName,
            firstName,
            middleName,
            birthPlace,
            nationality,
            citizenship,
            gender,
            ParseDate(birthDateFrom),
            ParseDate(birthDateTo),
            IdListParser.Parse(tagIds),
            ParseAttributeFilters(filters, profession, attr, value, min, max));

    private static IReadOnlyList<AttributeFilterDto> ParseAttributeFilters(
        string? filters,
        string? profession,
        string? attr,
        string? value,
        double? min,
        double? max)
    {
        if (!string.IsNullOrWhiteSpace(filters))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<AttributeFilterDto>>(filters, JsonOptions);
                if (parsed is null)
                {
                    throw new JsonException("Expected a JSON array.");
                }
                return parsed;
            }
            catch (JsonException ex)
            {
                throw new BadRequestException($"Invalid attribute filters: {ex.Message}");
            }
        }

        if (string.IsNullOrWhiteSpace(profession) && string.IsNullOrWhiteSpace(attr) &&
            string.IsNullOrWhiteSpace(value) && min is null && max is null)
        {
            return [];
        }

        return [new AttributeFilterDto(profession, attr, value, min, max)];
    }

    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParse(value, out var date) ? date : null;

    private static void ApplyFields(Person person, IPersonFields input)
    {
        person.LastName = input.LastName.Trim();
        person.FirstName = input.FirstName.Trim();
        person.MiddleName = TrimToNull(input.MiddleName);
        person.BirthDate = input.BirthDate;
        person.DeathDate = input.DeathDate;
        person.BirthPlace = TrimToNull(input.BirthPlace);
        person.Nationality = TrimToNull(input.Nationality);
        person.Citizenship = TrimToNull(input.Citizenship);
        person.Gender = input.Gender.Trim();
        person.Bio = TrimToNull(input.Bio);
    }

    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void ApplyProfessions(
        Person person,
        IReadOnlyDictionary<string, Dictionary<string, string>>? professions,
        bool merge)
    {
        if (!merge)
        {
            person.Profile.Professions = new Dictionary<string, Dictionary<string, string>>();
        }

        if (professions is null)
        {
            return;
        }

        foreach (var (profession, attributes) in professions)
        {
            if (merge && person.Profile.Professions.TryGetValue(profession, out var existing))
            {
                foreach (var (key, value) in attributes)
                {
                    existing[key] = value;
                }
                continue;
            }

            person.Profile.Professions[profession] = new Dictionary<string, string>(attributes);
        }
    }

    private static async Task<List<Tag>> LoadTagsAsync(AppDbContext db, IReadOnlyList<int>? tagIds, CancellationToken ct)
    {
        var ids = (tagIds ?? []).Distinct().ToArray();
        return await db.Tags.Where(x => ids.Contains(x.Id)).ToListAsync(ct);
    }

    private static async Task ValidateTagsAsync(AppDbContext db, IReadOnlyList<int>? tagIds, CancellationToken ct)
    {
        var ids = (tagIds ?? []).Distinct().ToArray();
        if (ids.Length != await db.Tags.CountAsync(x => ids.Contains(x.Id), ct))
        {
            throw new BadRequestException("One or more tag ids do not exist.");
        }
    }
}
