using LinkStorage.Web.Data;
using LinkStorage.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Services;

public sealed class NamedEntityService<T>(AppDbContext db) where T : class, INamedEntity, new()
{
    public async Task<IReadOnlyList<NamedItemDto>> ListAsync(CancellationToken cancellationToken)
    {
        return await db.Set<T>()
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new NamedItemDto(x.Id, x.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<NamedItemDto> CreateAsync(string name, CancellationToken cancellationToken)
    {
        name = Normalize(name);
        await EnsureUniqueAsync(name, null, cancellationToken);

        var entity = new T { Name = name };
        db.Set<T>().Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return new NamedItemDto(entity.Id, entity.Name);
    }

    public async Task<NamedItemDto> UpdateAsync(int id, string name, CancellationToken cancellationToken)
    {
        name = Normalize(name);
        var entity = await db.Set<T>().FindAsync([id], cancellationToken)
            ?? throw new KeyNotFoundException();
        await EnsureUniqueAsync(name, id, cancellationToken);

        entity.Name = name;
        await db.SaveChangesAsync(cancellationToken);
        return new NamedItemDto(entity.Id, entity.Name);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var entity = await db.Set<T>().FindAsync([id], cancellationToken)
            ?? throw new KeyNotFoundException();
        db.Set<T>().Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string Normalize(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            throw new BadRequestException("Name is required.");
        }

        return name;
    }

    private async Task EnsureUniqueAsync(string name, int? ignoredId, CancellationToken cancellationToken)
    {
        var lower = name.ToLower();
        var duplicate = await db.Set<T>().AnyAsync(
            x => x.Name.ToLower() == lower && (!ignoredId.HasValue || x.Id != ignoredId.Value),
            cancellationToken);

        if (duplicate)
        {
            throw new ConflictException($"An entry named '{name}' already exists.");
        }
    }
}
