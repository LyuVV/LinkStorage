using System.Text.Json;
using System.Text.Json.Serialization;

namespace LinkStorage.Web.Models;

public sealed record NamedItemDto(int Id, string Name);

public sealed record PersonSummaryDto(int Id, string FirstName, string LastName, string? PhotoPath)
{
    public string FullName => string.Join(' ', new[] { FirstName, LastName }
        .Where(x => !string.IsNullOrWhiteSpace(x)));
}

public sealed record LinkDto(
    int Id,
    string Url,
    string Title,
    string? Description,
    string? Language,
    string? ImagePath,
    int LinkTypeId,
    string LinkTypeName,
    DateTime CreatedAt,
    IReadOnlyList<NamedItemDto> Tags,
    IReadOnlyList<PersonSummaryDto> People,
    IReadOnlyList<NamedItemDto> Topics,
    double? Score = null);

public sealed record LinkWriteDto(
    string Url,
    string Title,
    string? Description,
    int LinkTypeId,
    IReadOnlyList<int>? TagIds = null,
    IReadOnlyList<int>? PersonIds = null,
    IReadOnlyList<int>? TopicIds = null,
    string? Language = null);

public sealed record PersonDto(
    int Id,
    string LastName,
    string FirstName,
    string? MiddleName,
    DateOnly? BirthDate,
    DateOnly? DeathDate,
    string? BirthPlace,
    string? Nationality,
    string? Citizenship,
    string Gender,
    string? PhotoPath,
    string? Bio,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Professions,
    IReadOnlyList<NamedItemDto> Tags)
{
    public string FullName => string.Join(' ', new[] { FirstName, LastName, MiddleName }
        .Where(x => !string.IsNullOrWhiteSpace(x)));
}

public interface IPersonFields
{
    string LastName { get; }
    string FirstName { get; }
    string? MiddleName { get; }
    DateOnly? BirthDate { get; }
    DateOnly? DeathDate { get; }
    string? BirthPlace { get; }
    string? Nationality { get; }
    string? Citizenship { get; }
    string Gender { get; }
    string? Bio { get; }
}

public sealed record PersonWriteDto(
    string LastName = "",
    string FirstName = "",
    string? MiddleName = null,
    DateOnly? BirthDate = null,
    DateOnly? DeathDate = null,
    string? BirthPlace = null,
    string? Nationality = null,
    string? Citizenship = null,
    string Gender = "",
    string? Bio = null,
    Dictionary<string, Dictionary<string, string>>? Professions = null,
    IReadOnlyList<int>? TagIds = null) : IPersonFields;

public sealed record PersonImportDto(
    string LastName = "",
    string FirstName = "",
    string? MiddleName = null,
    DateOnly? BirthDate = null,
    DateOnly? DeathDate = null,
    string? BirthPlace = null,
    string? Nationality = null,
    string? Citizenship = null,
    string Gender = "",
    string? Bio = null,
    Dictionary<string, Dictionary<string, string>>? Professions = null,
    IReadOnlyList<int>? TagIds = null) : IPersonFields
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record AttributeFilterDto(
    string? Profession,
    string? Attribute,
    string? Value,
    double? Min,
    double? Max);

public sealed record PersonFilterQuery(
    string? Q,
    string? LastName,
    string? FirstName,
    string? MiddleName,
    string? BirthPlace,
    string? Nationality,
    string? Citizenship,
    string? Gender,
    DateOnly? BirthDateFrom,
    DateOnly? BirthDateTo,
    int[] TagIds,
    IReadOnlyList<AttributeFilterDto> AttributeFilters);

public sealed record PersonQuery(PersonFilterQuery Filter, int Page, int PageSize);

public sealed record AvatarUrlDto(string Url);

public sealed record ImageUrlDto(string Url);

public sealed record ReadingListSummaryDto(
    int Id,
    string Name,
    string? Description,
    int LinkCount,
    int ReadCount,
    int UnreadCount);

public sealed record ReadingListItemDto(
    LinkDto Link,
    bool IsRead,
    DateTime? ReadAt,
    int SortOrder,
    DateTime AddedAt);

public sealed record ReadingListDto(
    int Id,
    string Name,
    string? Description,
    int LinkCount,
    int ReadCount,
    int UnreadCount,
    IReadOnlyList<ReadingListItemDto> Items);

public sealed record ReadingListWriteDto(string Name, string? Description);

public sealed record AddLinkRequest(int LinkId);

public sealed record SetReadRequest(bool IsRead);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record SearchQuery(
    string? Q,
    int[] TagIds,
    int[] PersonIds,
    int[] LinkTypeIds,
    int[] TopicIds,
    int? ReadingListId,
    string? ReadStatus,
    int Page,
    int PageSize);
