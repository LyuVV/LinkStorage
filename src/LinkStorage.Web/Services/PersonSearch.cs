using LinkStorage.Web.Data;
using LinkStorage.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Services;

public interface IPersonSearch
{
    Task<PagedResult<PersonDto>> SearchAsync(PersonQuery query, CancellationToken cancellationToken);
}

public sealed class PersonSearch(IPersonFilter filter) : IPersonSearch
{
    public async Task<PagedResult<PersonDto>> SearchAsync(PersonQuery query, CancellationToken cancellationToken)
    {
        var people = filter.Apply(query.Filter);

        var found = await people.ToListAsync(cancellationToken);
        var ordered = found
            .OrderBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .ThenBy(x => x.Id)
            .ToArray();

        var total = ordered.Length;
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var items = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(PersonMapper.ToDto)
            .ToArray();

        return new PagedResult<PersonDto>(items, total, page, pageSize);
    }
}
