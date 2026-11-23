using LinkStorage.Web.Models;

namespace LinkStorage.Web.Services;

public static class PersonMapper
{
    public static PersonDto ToDto(Person person) => new(
        person.Id,
        person.LastName,
        person.FirstName,
        person.MiddleName,
        person.BirthDate,
        person.DeathDate,
        person.BirthPlace,
        person.Nationality,
        person.Citizenship,
        person.Gender,
        person.PhotoPath,
        person.Bio,
        (person.Profile?.Professions ?? new())
            .ToDictionary(x => x.Key, x => (IReadOnlyDictionary<string, string>)x.Value),
        person.Tags.OrderBy(x => x.Name).Select(x => new NamedItemDto(x.Id, x.Name)).ToArray());
}
