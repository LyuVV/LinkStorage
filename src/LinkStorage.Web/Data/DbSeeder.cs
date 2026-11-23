using LinkStorage.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace LinkStorage.Web.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Links.AnyAsync(cancellationToken))
        {
            return;
        }

        var article = new LinkType { Name = "Article" };
        var video = new LinkType { Name = "Video" };
        var repository = new LinkType { Name = "Repository" };

        var dotnet = new Tag { Name = "dotnet" };
        var web = new Tag { Name = "web" };
        var database = new Tag { Name = "database" };
        var design = new Tag { Name = "design" };
        var languages = new Tag { Name = "languages" };

        var backend = new Topic { Name = "Backend" };
        var frontend = new Topic { Name = "Frontend" };
        var data = new Topic { Name = "Data" };

        var ada = new Person
        {
            FirstName = "Ada",
            LastName = "Lovelace",
            Bio = "Mathematical analytics and computing.",
            BirthDate = new DateOnly(1815, 12, 10),
            Gender = "female",
            Profile = new PersonProfile
            {
                Professions = new Dictionary<string, Dictionary<string, string>>
                {
                    ["scientist"] = new() { ["field"] = "Mathematics" }
                }
            },
            Tags = [dotnet, database]
        };
        var grace = new Person
        {
            FirstName = "Grace",
            LastName = "Hopper",
            Bio = "Compilers and programming languages.",
            BirthDate = new DateOnly(1906, 12, 9),
            Gender = "female",
            Profile = new PersonProfile
            {
                Professions = new Dictionary<string, Dictionary<string, string>>
                {
                    ["scientist"] = new() { ["field"] = "Computer science" }
                }
            },
            Tags = [dotnet, languages]
        };

        List<Link> links =
        [
            NewLink("https://learn.microsoft.com/ef/core/", "Entity Framework Core documentation",
                "Code First modeling, migrations, queries and change tracking for .NET data access.",
                article, [dotnet, database], [ada, grace], [backend, data]),
            NewLink("https://www.sqlite.org/fts5.html", "SQLite FTS5 extension",
                "Full-text search with bm25 ranking, external content tables and triggers.",
                article, [database], [grace], [data]),
            NewLink("https://developer.mozilla.org/en-US/docs/Web/API/Fetch_API", "Fetch API reference",
                "Making asynchronous network requests from plain JavaScript in the browser.",
                article, [web], [], [frontend]),
            NewLink("https://developer.mozilla.org/en-US/docs/Web/CSS/CSS_grid_layout", "CSS Grid Layout guide",
                "Two-dimensional grid based layout for modern web interfaces and dark themes.",
                article, [web, design], [], [frontend]),
            NewLink("https://dotnet.microsoft.com/", "ASP.NET Core 10 overview",
                "Minimal APIs, static files and dependency injection in modern ASP.NET Core.",
                article, [dotnet, web], [ada], [backend, frontend]),
            NewLink("https://www.sqlite.org/datatype3.html", "SQLite data types",
                "Storage classes, affinity rules and date time handling in SQLite databases.",
                article, [database], [grace], [data])
        ];
        db.Links.AddRange(links);

        db.ReadingLists.Add(new ReadingList
        {
            Name = "Weekend reading",
            Description = "A small starter reading list.",
            Items =
            [
                new ReadingListItem { Link = links[0], IsRead = true, ReadAt = DateTime.UtcNow, SortOrder = 1 },
                new ReadingListItem { Link = links[1], SortOrder = 2 },
                new ReadingListItem { Link = links[3], SortOrder = 3 }
            ]
        });

        await db.SaveChangesAsync(cancellationToken);
    }

    private static Link NewLink(
        string url,
        string title,
        string description,
        LinkType type,
        IReadOnlyCollection<Tag> tags,
        IReadOnlyCollection<Person> people,
        IReadOnlyCollection<Topic> topics) => new()
        {
            Url = url,
            Title = title,
            Description = description,
            Language = "en",
            LinkType = type,
            Tags = tags.ToList(),
            People = people.ToList(),
            Topics = topics.ToList()
        };
}
