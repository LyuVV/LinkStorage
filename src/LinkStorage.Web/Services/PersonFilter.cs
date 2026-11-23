using System.Text;
using LinkStorage.Web.Data;
using LinkStorage.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Services;

public interface IPersonFilter
{
    IQueryable<Person> Apply(PersonFilterQuery query);
}

public sealed class PersonFilter(AppDbContext db) : IPersonFilter
{
    public IQueryable<Person> Apply(PersonFilterQuery query)
    {
        var people = query.AttributeFilters.Count == 0
            ? db.People.AsQueryable()
            : ByAttributes(query.AttributeFilters);

        people = people.AsNoTracking().Include(x => x.Tags);

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = $"%{query.Q.Trim()}%";
            people = people.Where(x =>
                EF.Functions.Like(x.LastName, pattern) ||
                EF.Functions.Like(x.FirstName, pattern) ||
                (x.MiddleName != null && EF.Functions.Like(x.MiddleName, pattern)) ||
                (x.BirthPlace != null && EF.Functions.Like(x.BirthPlace, pattern)) ||
                (x.Nationality != null && EF.Functions.Like(x.Nationality, pattern)) ||
                (x.Citizenship != null && EF.Functions.Like(x.Citizenship, pattern)) ||
                EF.Functions.Like(x.Gender, pattern) ||
                (x.Bio != null && EF.Functions.Like(x.Bio, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.LastName))
        {
            var pattern = $"%{query.LastName.Trim()}%";
            people = people.Where(x => EF.Functions.Like(x.LastName, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.FirstName))
        {
            var pattern = $"%{query.FirstName.Trim()}%";
            people = people.Where(x => EF.Functions.Like(x.FirstName, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.MiddleName))
        {
            var pattern = $"%{query.MiddleName.Trim()}%";
            people = people.Where(x => x.MiddleName != null && EF.Functions.Like(x.MiddleName, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.BirthPlace))
        {
            var pattern = $"%{query.BirthPlace.Trim()}%";
            people = people.Where(x => x.BirthPlace != null && EF.Functions.Like(x.BirthPlace, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.Nationality))
        {
            var pattern = $"%{query.Nationality.Trim()}%";
            people = people.Where(x => x.Nationality != null && EF.Functions.Like(x.Nationality, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.Citizenship))
        {
            var pattern = $"%{query.Citizenship.Trim()}%";
            people = people.Where(x => x.Citizenship != null && EF.Functions.Like(x.Citizenship, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.Gender))
        {
            var pattern = $"%{query.Gender.Trim()}%";
            people = people.Where(x => EF.Functions.Like(x.Gender, pattern));
        }

        if (query.BirthDateFrom is { } from)
        {
            people = people.Where(x => x.BirthDate >= from);
        }

        if (query.BirthDateTo is { } to)
        {
            people = people.Where(x => x.BirthDate <= to);
        }

        if (query.TagIds.Length > 0)
        {
            var tagIds = query.TagIds;
            people = people.Where(x => x.Tags.Count(tag => tagIds.Contains(tag.Id)) == tagIds.Length);
        }

        return people;
    }

    public static string JsonPath(params string[] segments) =>
        "$" + string.Concat(segments.Select(segment =>
            $".\"{segment.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\""));

    private IQueryable<Person> ByAttributes(IReadOnlyList<AttributeFilterDto> filters)
    {
        var sql = new StringBuilder("SELECT * FROM \"People\" WHERE 1=1");
        var parameters = new List<object>();

        foreach (var filter in filters)
        {
            var profession = filter.Profession?.Trim();
            var attribute = filter.Attribute?.Trim();

            if (!string.IsNullOrWhiteSpace(profession))
            {
                var path = AddParameter(parameters, JsonPath(profession));
                sql.Append($" AND json_extract(json_extract(\"Profile\", '$.Professions'), {path}) IS NOT NULL");
            }

            if (string.IsNullOrWhiteSpace(attribute) || string.IsNullOrWhiteSpace(profession))
            {
                continue;
            }

            var attributePath = AddParameter(parameters, JsonPath(profession, attribute));
            var extract = $"json_extract(json_extract(\"Profile\", '$.Professions'), {attributePath})";
            var value = filter.Value?.Trim();
            var hasValue = !string.IsNullOrWhiteSpace(value);

            if (hasValue)
            {
                var valueParameter = AddParameter(parameters, value!);
                sql.Append($" AND INSTR(LOWER(CAST({extract} AS TEXT)), LOWER({valueParameter})) > 0");
            }

            if (filter.Min is { } min)
            {
                var minParameter = AddParameter(parameters, min);
                sql.Append($" AND CAST({extract} AS REAL) >= {minParameter}");
            }

            if (filter.Max is { } max)
            {
                var maxParameter = AddParameter(parameters, max);
                sql.Append($" AND CAST({extract} AS REAL) <= {maxParameter}");
            }

            if (!hasValue && filter.Min is null && filter.Max is null)
            {
                sql.Append($" AND {extract} IS NOT NULL");
            }
        }

        return db.People.FromSqlRaw(sql.ToString(), [.. parameters]);
    }

    private static string AddParameter(List<object> parameters, object value)
    {
        var index = parameters.Count;
        parameters.Add(value);
        return $"{{{index}}}";
    }
}
