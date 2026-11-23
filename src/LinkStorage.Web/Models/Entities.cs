namespace LinkStorage.Web.Models;

public interface INamedEntity
{
    int Id { get; set; }
    string Name { get; set; }
}

public sealed class LinkType : INamedEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ICollection<Link> Links { get; set; } = new List<Link>();
}

public sealed class Tag : INamedEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ICollection<Link> Links { get; set; } = new List<Link>();
    public ICollection<Person> People { get; set; } = new List<Person>();
}

public sealed class Topic : INamedEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ICollection<Link> Links { get; set; } = new List<Link>();
}

public sealed class Person
{
    public const int PhotoPathMaxLength = 300;

    public int Id { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public DateOnly? BirthDate { get; set; }
    public DateOnly? DeathDate { get; set; }
    public string? BirthPlace { get; set; }
    public string? Nationality { get; set; }
    public string? Citizenship { get; set; }
    public string Gender { get; set; } = string.Empty;
    public string? PhotoPath { get; set; }
    public string? Bio { get; set; }
    public PersonProfile Profile { get; set; } = new();
    public ICollection<Tag> Tags { get; set; } = new List<Tag>();
    public ICollection<Link> Links { get; set; } = new List<Link>();

    public string FullName => string.Join(' ', new[] { FirstName, LastName, MiddleName }
        .Where(x => !string.IsNullOrWhiteSpace(x)));
}

public sealed class Link
{
    public const int ImagePathMaxLength = 300;

    public int Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Language { get; set; }
    public string? ImagePath { get; set; }
    public int LinkTypeId { get; set; }
    public LinkType LinkType { get; set; } = null!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<Tag> Tags { get; set; } = new List<Tag>();
    public ICollection<Person> People { get; set; } = new List<Person>();
    public ICollection<Topic> Topics { get; set; } = new List<Topic>();
    public ICollection<ReadingListItem> ReadingListItems { get; set; } = new List<ReadingListItem>();
}

public sealed class ReadingList
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public ICollection<ReadingListItem> Items { get; set; } = new List<ReadingListItem>();
}

public sealed class ReadingListItem
{
    public int ReadingListId { get; set; }
    public int LinkId { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public int SortOrder { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    public ReadingList ReadingList { get; set; } = null!;
    public Link Link { get; set; } = null!;
}

public sealed class LinkTag
{
    public int LinkId { get; set; }
    public int TagId { get; set; }
    public Link Link { get; set; } = null!;
    public Tag Tag { get; set; } = null!;
}

public sealed class LinkPerson
{
    public int LinkId { get; set; }
    public int PersonId { get; set; }
    public Link Link { get; set; } = null!;
    public Person Person { get; set; } = null!;
}

public sealed class LinkTopic
{
    public int LinkId { get; set; }
    public int TopicId { get; set; }
    public Link Link { get; set; } = null!;
    public Topic Topic { get; set; } = null!;
}

public sealed class PersonTag
{
    public int PersonId { get; set; }
    public int TagId { get; set; }
    public Person Person { get; set; } = null!;
    public Tag Tag { get; set; } = null!;
}
