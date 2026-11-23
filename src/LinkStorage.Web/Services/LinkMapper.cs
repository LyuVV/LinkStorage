using LinkStorage.Web.Models;

namespace LinkStorage.Web.Services;

public static class LinkMapper
{
    public static LinkDto ToDto(Link link, double? score = null) => new(
        link.Id,
        link.Url,
        link.Title,
        link.Description,
        link.Language,
        link.ImagePath,
        link.LinkTypeId,
        link.LinkType?.Name ?? string.Empty,
        link.CreatedAt,
        link.Tags.OrderBy(x => x.Name).Select(x => new NamedItemDto(x.Id, x.Name)).ToArray(),
        link.People.OrderBy(x => x.LastName).ThenBy(x => x.FirstName)
            .Select(x => new PersonSummaryDto(x.Id, x.FirstName, x.LastName, x.PhotoPath)).ToArray(),
        link.Topics.OrderBy(x => x.Name).Select(x => new NamedItemDto(x.Id, x.Name)).ToArray(),
        score);
}
