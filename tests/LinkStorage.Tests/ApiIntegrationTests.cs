using System.Net.Http.Json;
using System.Text.Json;

namespace LinkStorage.Tests;

public class ApiIntegrationTests
{
    [Fact]
    public async Task Health_ReturnsOk()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var health = await GetJsonAsync(client, "/api/health");

        Assert.Equal("ok", health.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Search_RanksTitleMatchesHigher_AndAppliesFilters()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var tag = await PostAsync(client, "/api/tags", new { name = "database" });
        var typeId = type.GetProperty("id").GetInt32();
        var tagId = tag.GetProperty("id").GetInt32();

        var tagged = await PostAsync(client, "/api/links", new
        {
            url = "https://example.com/title-match",
            title = "SQLite indexing guide",
            description = "Unrelated description.",
            linkTypeId = typeId,
            tagIds = new[] { tagId }
        });
        await PostAsync(client, "/api/links", new
        {
            url = "https://example.com/description-match",
            title = "Another link",
            description = "Mentions sqlite sqlite sqlite several times.",
            linkTypeId = typeId,
            tagIds = Array.Empty<int>()
        });

        var result = await GetJsonAsync(client, "/api/search?q=sqlite");
        Assert.Equal(2, result.GetProperty("total").GetInt32());
        Assert.Equal("SQLite indexing guide", result.GetProperty("items")[0].GetProperty("title").GetString());
        Assert.True(result.GetProperty("items")[0].GetProperty("score").GetSingle() > 0);

        var filtered = await GetJsonAsync(client, $"/api/search?q=sqlite&tagIds={tagId}");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        Assert.Equal("SQLite indexing guide", filtered.GetProperty("items")[0].GetProperty("title").GetString());

        var list = await PostAsync(client, "/api/reading-lists", new { name = "Reading" });
        var listId = list.GetProperty("id").GetInt32();
        await PostAsync(client, $"/api/reading-lists/{listId}/links", new { linkId = tagged.GetProperty("id").GetInt32() });

        var unread = await GetJsonAsync(client, $"/api/search?readingListId={listId}&readStatus=unread");
        Assert.Equal(1, unread.GetProperty("total").GetInt32());

        await PatchAsync(client, $"/api/reading-lists/{listId}/links/{tagged.GetProperty("id").GetInt32()}", new { isRead = true });
        var read = await GetJsonAsync(client, $"/api/search?readingListId={listId}&readStatus=read");
        Assert.Equal(1, read.GetProperty("total").GetInt32());
        Assert.Equal(0, (await GetJsonAsync(client, $"/api/search?readingListId={listId}&readStatus=unread")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task LinkCrud_KeepsFullTextIndexInSync()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var typeId = type.GetProperty("id").GetInt32();

        var created = await PostAsync(client, "/api/links", new
        {
            url = "https://example.com/original",
            title = "Alpha uniqueword guide",
            description = "Original description.",
            language = "en",
            linkTypeId = typeId,
            tagIds = Array.Empty<int>(),
            personIds = Array.Empty<int>(),
            topicIds = Array.Empty<int>()
        });
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal("en", created.GetProperty("language").GetString());
        Assert.Equal(1, (await GetJsonAsync(client, "/api/search?q=uniqueword")).GetProperty("total").GetInt32());

        var updated = await client.PutAsJsonAsync($"/api/links/{id}", new
        {
            url = "https://example.com/updated",
            title = "Beta differentword guide",
            description = "Updated description.",
            language = "fr",
            linkTypeId = typeId,
            tagIds = Array.Empty<int>(),
            personIds = Array.Empty<int>(),
            topicIds = Array.Empty<int>()
        });
        Assert.True(updated.IsSuccessStatusCode, await updated.Content.ReadAsStringAsync());
        Assert.Equal("fr", (await GetJsonAsync(updated)).GetProperty("language").GetString());
        Assert.Equal(0, (await GetJsonAsync(client, "/api/search?q=uniqueword")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await GetJsonAsync(client, "/api/search?q=differentword")).GetProperty("total").GetInt32());

        var deleted = await client.DeleteAsync($"/api/links/{id}");
        Assert.True(deleted.IsSuccessStatusCode);
        Assert.Equal(0, (await GetJsonAsync(client, "/api/search?q=differentword")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ReadingList_TracksProgressAndSupportsBulkOperations()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var typeId = type.GetProperty("id").GetInt32();
        var first = await CreateLinkAsync(client, typeId, "https://example.com/1", "First link");
        var second = await CreateLinkAsync(client, typeId, "https://example.com/2", "Second link");

        var list = await PostAsync(client, "/api/reading-lists", new { name = "Queue", description = "Test queue" });
        var listId = list.GetProperty("id").GetInt32();
        Assert.Equal(0, list.GetProperty("linkCount").GetInt32());

        await PostAsync(client, $"/api/reading-lists/{listId}/links", new { linkId = first });
        await PostAsync(client, $"/api/reading-lists/{listId}/links", new { linkId = second });

        var conflict = await client.PostAsJsonAsync($"/api/reading-lists/{listId}/links", new { linkId = first });
        Assert.Equal(System.Net.HttpStatusCode.Conflict, conflict.StatusCode);

        var toggled = await PatchAsync(client, $"/api/reading-lists/{listId}/links/{first}", new { isRead = true });
        Assert.Equal(2, toggled.GetProperty("linkCount").GetInt32());
        Assert.Equal(1, toggled.GetProperty("readCount").GetInt32());
        Assert.Equal(1, toggled.GetProperty("unreadCount").GetInt32());
        Assert.True(toggled.GetProperty("items")[0].GetProperty("isRead").GetBoolean());

        var readAll = await PostAsync(client, $"/api/reading-lists/{listId}/read-all", new { });
        Assert.Equal(2, readAll.GetProperty("readCount").GetInt32());

        var reset = await PostAsync(client, $"/api/reading-lists/{listId}/reset", new { });
        Assert.Equal(0, reset.GetProperty("readCount").GetInt32());
        Assert.Equal(2, reset.GetProperty("unreadCount").GetInt32());

        var removed = await client.DeleteAsync($"/api/reading-lists/{listId}/links/{first}");
        Assert.True(removed.IsSuccessStatusCode);
        var detail = await GetJsonAsync(client, $"/api/reading-lists/{listId}");
        Assert.Equal(1, detail.GetProperty("linkCount").GetInt32());
    }

    [Fact]
    public async Task PersonPhotoUpload_StoresAndServesFile()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var person = await PostAsync(client, "/api/people", new
        {
            firstName = "Ada",
            lastName = "Lovelace", gender = "unspecified",
            bio = "Mathematician",
            tagIds = Array.Empty<int>()
        });
        var personId = person.GetProperty("id").GetInt32();

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]), "photo", "avatar.png");
        var uploaded = await client.PostAsync($"/api/people/{personId}/photo", form);
        Assert.True(uploaded.IsSuccessStatusCode, await uploaded.Content.ReadAsStringAsync());

        var body = await JsonDocument.ParseAsync(await uploaded.Content.ReadAsStreamAsync());
        var path = body.RootElement.GetProperty("photoPath").GetString();
        Assert.NotNull(path);
        Assert.StartsWith("/uploads/", path);
        Assert.EndsWith(".png", path);
        Assert.True((await client.GetAsync(path)).IsSuccessStatusCode);

        var deleted = await client.DeleteAsync($"/api/people/{personId}/photo");
        Assert.True(deleted.IsSuccessStatusCode);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task TaxonomyCrud_EnforcesUniqueNamesAndNotFoundResponses()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var tag = await PostAsync(client, "/api/tags", new { name = "  database  " });
        var tagId = tag.GetProperty("id").GetInt32();
        Assert.Equal("database", tag.GetProperty("name").GetString());

        var duplicate = await client.PostAsJsonAsync("/api/tags", new { name = "DATABASE" });
        Assert.Equal(System.Net.HttpStatusCode.Conflict, duplicate.StatusCode);

        var other = await PostAsync(client, "/api/tags", new { name = "search" });
        var otherId = other.GetProperty("id").GetInt32();

        var blank = await client.PostAsJsonAsync("/api/tags", new { name = "   " });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, blank.StatusCode);

        var renamed = await client.PutAsJsonAsync($"/api/tags/{tagId}", new { name = "databases" });
        Assert.True(renamed.IsSuccessStatusCode, await renamed.Content.ReadAsStringAsync());

        var duplicateRename = await client.PutAsJsonAsync($"/api/tags/{otherId}", new { name = " Databases " });
        Assert.Equal(System.Net.HttpStatusCode.Conflict, duplicateRename.StatusCode);

        var missing = await client.PutAsJsonAsync("/api/tags/999999", new { name = "missing" });
        Assert.Equal(System.Net.HttpStatusCode.NotFound, missing.StatusCode);

        var deleted = await client.DeleteAsync($"/api/tags/{tagId}");
        Assert.Equal(System.Net.HttpStatusCode.NoContent, deleted.StatusCode);

        var deleteAgain = await client.DeleteAsync($"/api/tags/{tagId}");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, deleteAgain.StatusCode);

        var remaining = await GetJsonAsync(client, "/api/tags");
        Assert.DoesNotContain(remaining.EnumerateArray(), x => x.GetProperty("id").GetInt32() == tagId);
    }

    [Fact]
    public async Task Validation_ReturnsBadRequestForInvalidPayloads()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var typeId = type.GetProperty("id").GetInt32();

        var invalidUrl = await client.PostAsJsonAsync("/api/links", new
        {
            url = "ftp://example.com/file",
            title = "Invalid URL",
            linkTypeId = typeId
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalidUrl.StatusCode);

        var missingTitle = await client.PostAsJsonAsync("/api/links", new
        {
            url = "https://example.com/valid",
            title = "   ",
            linkTypeId = typeId
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, missingTitle.StatusCode);

        var unknownType = await client.PostAsJsonAsync("/api/links", new
        {
            url = "https://example.com/valid",
            title = "Unknown type",
            linkTypeId = 999999
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, unknownType.StatusCode);

        var unknownTag = await client.PostAsJsonAsync("/api/links", new
        {
            url = "https://example.com/valid",
            title = "Unknown tag",
            linkTypeId = typeId,
            tagIds = new[] { 999999 }
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, unknownTag.StatusCode);

        var blankPerson = await client.PostAsJsonAsync("/api/people", new { firstName = "   ", lastName = "Lovelace", gender = "unspecified" });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, blankPerson.StatusCode);

        var missingGender = await client.PostAsJsonAsync("/api/people", new
        {
            firstName = "Ada",
            lastName = "Lovelace",
            gender = "   "
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, missingGender.StatusCode);

        var unknownPersonTag = await client.PostAsJsonAsync("/api/people", new
        {
            firstName = "Ada",
            lastName = "Lovelace", gender = "unspecified",
            tagIds = new[] { 999999 }
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, unknownPersonTag.StatusCode);

        var person = await PostAsync(client, "/api/people", new
        {
            firstName = "Grace",
            lastName = "Hopper", gender = "unspecified",
            bio = (string?)null,
            tagIds = Array.Empty<int>()
        });
        var personId = person.GetProperty("id").GetInt32();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("not an image")), "photo", "notes.txt");
        var invalidPhoto = await client.PostAsync($"/api/people/{personId}/photo", form);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalidPhoto.StatusCode);
    }

    [Fact]
    public async Task Search_AppliesPersonTypeTopicAndPagingFilters()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var articleType = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var videoType = await PostAsync(client, "/api/link-types", new { name = "Video" });
        var tag = await PostAsync(client, "/api/tags", new { name = "database" });
        var firstPerson = await PostAsync(client, "/api/people", new
        {
            firstName = "Grace",
            lastName = "Hopper", gender = "unspecified",
            bio = (string?)null,
            tagIds = Array.Empty<int>()
        });
        var secondPerson = await PostAsync(client, "/api/people", new
        {
            firstName = "Ada",
            lastName = "Lovelace", gender = "unspecified",
            bio = (string?)null,
            tagIds = Array.Empty<int>()
        });
        var firstTopic = await PostAsync(client, "/api/topics", new { name = "storage" });
        var secondTopic = await PostAsync(client, "/api/topics", new { name = "web" });

        await CreateLinkAsync(client, articleType.GetProperty("id").GetInt32(),
            "https://example.com/alpha", "Alpha keyword",
            [tag.GetProperty("id").GetInt32()],
            [firstPerson.GetProperty("id").GetInt32()],
            [firstTopic.GetProperty("id").GetInt32()]);
        await CreateLinkAsync(client, videoType.GetProperty("id").GetInt32(),
            "https://example.com/beta", "Beta keyword",
            Array.Empty<int>(),
            [secondPerson.GetProperty("id").GetInt32()],
            [secondTopic.GetProperty("id").GetInt32()]);
        await CreateLinkAsync(client, articleType.GetProperty("id").GetInt32(),
            "https://example.com/gamma", "Gamma keyword",
            Array.Empty<int>(),
            [firstPerson.GetProperty("id").GetInt32()],
            [secondTopic.GetProperty("id").GetInt32()]);

        Assert.Equal(3, (await GetJsonAsync(client, "/api/search?q=keyword")).GetProperty("total").GetInt32());
        Assert.Equal(2, (await GetJsonAsync(client, $"/api/search?q=keyword&linkTypeIds={articleType.GetProperty("id").GetInt32()}")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await GetJsonAsync(client, $"/api/search?q=keyword&personIds={secondPerson.GetProperty("id").GetInt32()}")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await GetJsonAsync(client, $"/api/search?q=keyword&topicIds={firstTopic.GetProperty("id").GetInt32()}")).GetProperty("total").GetInt32());

        var combined = await GetJsonAsync(client,
            $"/api/search?q=keyword&tagIds={tag.GetProperty("id").GetInt32()}" +
            $"&personIds={firstPerson.GetProperty("id").GetInt32()}" +
            $"&linkTypeIds={articleType.GetProperty("id").GetInt32()}" +
            $"&topicIds={firstTopic.GetProperty("id").GetInt32()}");
        Assert.Equal(1, combined.GetProperty("total").GetInt32());
        Assert.Equal("Alpha keyword", combined.GetProperty("items")[0].GetProperty("title").GetString());

        var paged = await GetJsonAsync(client, "/api/search?q=keyword&page=2&pageSize=1");
        Assert.Equal(3, paged.GetProperty("total").GetInt32());
        Assert.Equal(2, paged.GetProperty("page").GetInt32());
        Assert.Single(paged.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task LinkWithHashtags_CreatesAttachesAndRemovesTags()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var typeId = type.GetProperty("id").GetInt32();
        var explicitTag = await PostAsync(client, "/api/tags", new { name = "explicit" });
        var explicitTagId = explicitTag.GetProperty("id").GetInt32();

        var created = await PostAsync(client, "/api/links", new
        {
            url = "https://example.com/hashtags",
            title = "SQLite #database guide",
            description = "Notes about #Database and #EF_Core.",
            linkTypeId = typeId,
            tagIds = new[] { explicitTagId }
        });

        var names = created.GetProperty("tags").EnumerateArray()
            .Select(x => x.GetProperty("name").GetString())
            .ToArray();
        Assert.Equal(3, names.Length);
        Assert.Contains(names, x => string.Equals(x, "database", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(names, x => string.Equals(x, "EF_Core", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("explicit", names);

        var tags = await GetJsonAsync(client, "/api/tags");
        Assert.Equal(3, tags.EnumerateArray().Count());
        var databaseTag = tags.EnumerateArray()
            .First(x => string.Equals(x.GetProperty("name").GetString(), "database", StringComparison.OrdinalIgnoreCase));
        var filtered = await GetJsonAsync(client,
            $"/api/search?q=sqlite&tagIds={databaseTag.GetProperty("id").GetInt32()}");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());

        var updatedResponse = await client.PutAsJsonAsync($"/api/links/{created.GetProperty("id").GetInt32()}", new
        {
            url = "https://example.com/hashtags",
            title = "Renamed without hashtags",
            description = "No tags in this text.",
            linkTypeId = typeId,
            tagIds = new[] { explicitTagId }
        });
        Assert.True(updatedResponse.IsSuccessStatusCode, await updatedResponse.Content.ReadAsStringAsync());
        var updated = await GetJsonAsync(updatedResponse);
        var remaining = updated.GetProperty("tags").EnumerateArray()
            .Select(x => x.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Equal(["explicit"], remaining);
    }

    [Fact]
    public async Task PersonProfile_SearchFiltersAndRelatedLinksWork()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var tag = await PostAsync(client, "/api/tags", new { name = "dotnet" });
        var tagId = tag.GetProperty("id").GetInt32();
        var adaProfessions = await BuildProfessionsAsync(client,
            ("athlete", new[] { ("height", "165"), ("weight", "52.5"), ("sport", "fencing") }),
            ("scientist", new[] { ("field", "mathematics") }));
        var graceProfessions = await BuildProfessionsAsync(client,
            ("athlete", new[] { ("height", "170"), ("weight", "58"), ("sport", "running") }));
        var updatedProfessions = await BuildProfessionsAsync(client,
            ("scientist", new[] { ("field", "computing") }));

        var ada = await PostAsync(client, "/api/people", new
        {
            lastName = "Lovelace",
            firstName = "Ada",
            middleName = "Byron",
            bio = "Mathematician",
            gender = "female",
            birthDate = "1815-12-10",
            birthPlace = "London",
            nationality = "British",
            professions = adaProfessions,
            tagIds = new[] { tagId }
        });
        var adaId = ada.GetProperty("id").GetInt32();
        Assert.Equal("Ada Lovelace Byron", ada.GetProperty("fullName").GetString());
        Assert.Equal("female", ada.GetProperty("gender").GetString());
        Assert.Equal("1815-12-10", ada.GetProperty("birthDate").GetString());
        Assert.Equal("fencing", ada.GetProperty("professions").GetProperty("athlete").GetProperty("sport").GetString());

        var grace = await PostAsync(client, "/api/people", new
        {
            lastName = "Hopper", gender = "unspecified",
            firstName = "Grace",
            birthDate = "1906-12-09",
            professions = graceProfessions,
            tagIds = Array.Empty<int>()
        });
        var graceId = grace.GetProperty("id").GetInt32();

        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var linkId = await CreateLinkAsync(client, type.GetProperty("id").GetInt32(),
            "https://example.com/ada", "Ada article", personIds: [adaId]);

        var links = await GetJsonAsync(client, $"/api/people/{adaId}/links");
        var related = links.EnumerateArray().ToArray();
        Assert.Single(related);
        Assert.Equal(linkId, related[0].GetProperty("id").GetInt32());
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync("/api/people/999999/links")).StatusCode);

        var byFields = await GetJsonAsync(client,
            $"/api/people/search?firstName=ad&birthPlace=lond&tagIds={tagId}");
        Assert.Equal(1, byFields.GetProperty("total").GetInt32());
        Assert.Equal("Ada Lovelace Byron", byFields.GetProperty("items")[0].GetProperty("fullName").GetString());

        var byBirthDate = await GetJsonAsync(client, "/api/people/search?birthDateFrom=1900-01-01");
        Assert.Equal(1, byBirthDate.GetProperty("total").GetInt32());
        Assert.Equal(graceId, byBirthDate.GetProperty("items")[0].GetProperty("id").GetInt32());

        var byGender = await GetJsonAsync(client, "/api/people/search?gender=female");
        Assert.Equal(1, byGender.GetProperty("total").GetInt32());
        Assert.Equal(adaId, byGender.GetProperty("items")[0].GetProperty("id").GetInt32());

        var byProfession = await GetJsonAsync(client, "/api/people?profession=scientist");
        Assert.Single(byProfession.EnumerateArray());
        Assert.Equal(adaId, byProfession[0].GetProperty("id").GetInt32());

        var byAttribute = await GetJsonAsync(client, "/api/people?profession=athlete&attr=height&min=168");
        Assert.Single(byAttribute.EnumerateArray());
        Assert.Equal(graceId, byAttribute[0].GetProperty("id").GetInt32());

        var noMatches = await GetJsonAsync(client, "/api/people?profession=athlete&attr=height&min=200");
        Assert.Empty(noMatches.EnumerateArray());

        var missingRequired = await client.PostAsJsonAsync("/api/people", new
        {
            lastName = "Tall",
            firstName = "Someone",
            gender = "unspecified",
            professions = new Dictionary<string, Dictionary<string, string>>
            {
                ["athlete"] = new() { ["height"] = "180" }
            }
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, missingRequired.StatusCode);

        var unknownProfession = await PostAsync(client, "/api/people", new
        {
            lastName = "Unknown", gender = "unspecified",
            firstName = "Profession",
            professions = new Dictionary<string, Dictionary<string, string>>
            {
                ["explorer"] = new() { ["region"] = "Arctic" }
            }
        });
        Assert.Equal("Arctic", unknownProfession.GetProperty("professions").GetProperty("explorer").GetProperty("region").GetString());

        var invalidDate = await client.PostAsJsonAsync("/api/people", new
        {
            lastName = "Future", gender = "unspecified",
            firstName = "Person",
            birthDate = "2999-01-01"
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalidDate.StatusCode);

        var updated = await client.PutAsJsonAsync($"/api/people/{adaId}", new
        {
            lastName = "Byron", gender = "unspecified",
            firstName = "Ada",
            professions = updatedProfessions,
            tagIds = Array.Empty<int>()
        });
        Assert.True(updated.IsSuccessStatusCode, await updated.Content.ReadAsStringAsync());
        var updatedBody = await GetJsonAsync(updated);
        Assert.Equal("Ada Byron", updatedBody.GetProperty("fullName").GetString());
        Assert.Equal("computing", updatedBody.GetProperty("professions").GetProperty("scientist").GetProperty("field").GetString());
        Assert.Empty(updatedBody.GetProperty("tags").EnumerateArray());
    }

    [Fact]
    public async Task ImportPeople_IsIdempotentAndAcceptsMultipleProfessions()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var professions = await BuildProfessionsAsync(client,
            ("scientist", new[] { ("field", "physics") }),
            ("actor", new[] { ("known_for", "documentary") }));

        var payload = new[]
        {
            new
            {
                lastName = "Curie", gender = "female",
                firstName = "Marie",
                birthDate = "1867-11-07",
                nationality = "Polish",
                professions
            }
        };

        var first = await PostAsync(client, "/api/import/people", payload);
        Assert.Equal(1, first.GetProperty("created").GetInt32());
        Assert.Equal(0, first.GetProperty("updated").GetInt32());

        var second = await PostAsync(client, "/api/import/people", payload);
        Assert.Equal(0, second.GetProperty("created").GetInt32());
        Assert.Equal(1, second.GetProperty("updated").GetInt32());

        var people = await GetJsonAsync(client, "/api/people?profession=scientist");
        Assert.Single(people.EnumerateArray());
        Assert.Equal("documentary", people[0].GetProperty("professions").GetProperty("actor").GetProperty("known_for").GetString());
    }

    [Fact]
    public async Task ProfessionsEndpoint_ReturnsRequiredFieldsByProfession()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();

        var schemas = await GetJsonAsync(client, "/api/professions");
        Assert.All(schemas.EnumerateObject(), property =>
            Assert.True(property.Value.EnumerateArray().Any(), $"{property.Name} has no required fields"));
        Assert.Contains("height", schemas.GetProperty("athlete").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains("driving_license", schemas.GetProperty("driver").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains("genres", schemas.GetProperty("actor").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task PersonAttributeValueFilter_MatchesValuesAndRanges()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var driverProfessions = await BuildProfessionsAsync(client,
            ("driver", new[] { ("driving_license", "A2") }));
        var actorProfessions = await BuildProfessionsAsync(client,
            ("actor", new[] { ("genres", "comedy, drama") }));
        var athleteProfessions = await BuildProfessionsAsync(client,
            ("athlete", new[] { ("height", "172"), ("weight", "70"), ("sport", "running") }));
        var tallProfessions = await BuildProfessionsAsync(client,
            ("athlete", new[] { ("height", "180"), ("weight", "80"), ("sport", "running") }));

        var driver = await PostAsync(client, "/api/people", new
        {
            lastName = "Driver", firstName = "Test", gender = "unspecified",
            professions = driverProfessions
        });
        var actor = await PostAsync(client, "/api/people", new
        {
            lastName = "Actor", firstName = "Test", gender = "unspecified",
            professions = actorProfessions
        });
        var athlete = await PostAsync(client, "/api/people", new
        {
            lastName = "Athlete", firstName = "Test", gender = "unspecified",
            professions = athleteProfessions
        });
        await PostAsync(client, "/api/people", new
        {
            lastName = "Tall", firstName = "Test", gender = "unspecified",
            professions = tallProfessions
        });

        var byLicense = await GetJsonAsync(client, "/api/people?profession=driver&attr=driving_license&value=A2");
        Assert.Single(byLicense.EnumerateArray());
        Assert.Equal(driver.GetProperty("id").GetInt32(), byLicense[0].GetProperty("id").GetInt32());

        var caseInsensitive = await GetJsonAsync(client, "/api/people?profession=driver&attr=driving_license&value=a2");
        Assert.Single(caseInsensitive.EnumerateArray());

        Assert.Empty((await GetJsonAsync(client, "/api/people?profession=driver&attr=driving_license&value=B1")).EnumerateArray());

        var byGenre = await GetJsonAsync(client, "/api/people?profession=actor&attr=genres&value=comedy");
        Assert.Single(byGenre.EnumerateArray());
        Assert.Equal(actor.GetProperty("id").GetInt32(), byGenre[0].GetProperty("id").GetInt32());

        var partialGenre = await GetJsonAsync(client, "/api/people?profession=actor&attr=genres&value=COM");
        Assert.Single(partialGenre.EnumerateArray());

        Assert.Empty((await GetJsonAsync(client, "/api/people?profession=driver&attr=genres&value=comedy")).EnumerateArray());

        var byRange = await GetJsonAsync(client, "/api/people?profession=athlete&attr=height&min=170&max=175");
        Assert.Single(byRange.EnumerateArray());
        Assert.Equal(athlete.GetProperty("id").GetInt32(), byRange[0].GetProperty("id").GetInt32());

        var outsideRange = await GetJsonAsync(client, "/api/people?profession=athlete&attr=height&min=170&max=160");
        Assert.Empty(outsideRange.EnumerateArray());
    }

    [Fact]
    public async Task SearchAndPeople_MultipleTagsRequireAllTags()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var typeId = type.GetProperty("id").GetInt32();
        var alpha = (await PostAsync(client, "/api/tags", new { name = "alpha" })).GetProperty("id").GetInt32();
        var beta = (await PostAsync(client, "/api/tags", new { name = "beta" })).GetProperty("id").GetInt32();

        var both = await CreateLinkAsync(client, typeId, "https://example.com/both", "Both tags", tagIds: [alpha, beta]);
        await CreateLinkAsync(client, typeId, "https://example.com/alpha", "Alpha only", tagIds: [alpha]);
        await CreateLinkAsync(client, typeId, "https://example.com/beta", "Beta only", tagIds: [beta]);

        var links = await GetJsonAsync(client, $"/api/search?tagIds={alpha},{beta}");
        Assert.Equal(1, links.GetProperty("total").GetInt32());
        Assert.Equal(both, links.GetProperty("items")[0].GetProperty("id").GetInt32());

        var bothPerson = await PostAsync(client, "/api/people", new
        {
            lastName = "Both", firstName = "Test", gender = "unspecified", tagIds = new[] { alpha, beta }
        });
        await PostAsync(client, "/api/people", new
        {
            lastName = "Alpha", firstName = "Test", gender = "unspecified", tagIds = new[] { alpha }
        });

        var people = await GetJsonAsync(client, $"/api/people/search?tagIds={alpha},{beta}");
        Assert.Equal(1, people.GetProperty("total").GetInt32());
        Assert.Equal(bothPerson.GetProperty("id").GetInt32(), people.GetProperty("items")[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task People_MultipleAttributeFiltersRequireAllMatches()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var matchingProfessions = await BuildProfessionsAsync(client,
            ("driver", new[] { ("driving_license", "A2") }),
            ("actor", new[] { ("genres", "comedy, drama"), ("height", "172") }));
        var tallProfessions = await BuildProfessionsAsync(client,
            ("actor", new[] { ("genres", "comedy, drama"), ("height", "180") }));
        var otherLicenseProfessions = await BuildProfessionsAsync(client,
            ("driver", new[] { ("driving_license", "B1") }));

        var matching = await PostAsync(client, "/api/people", new
        {
            lastName = "Match", firstName = "Test", gender = "unspecified", professions = matchingProfessions
        });
        await PostAsync(client, "/api/people", new
        {
            lastName = "Tall", firstName = "Test", gender = "unspecified", professions = tallProfessions
        });
        await PostAsync(client, "/api/people", new
        {
            lastName = "Other", firstName = "Test", gender = "unspecified", professions = otherLicenseProfessions
        });

        var filters = new[]
        {
            new { profession = "driver", attribute = "driving_license", value = (string?)"A2", min = (double?)null, max = (double?)null },
            new { profession = "actor", attribute = "genres", value = (string?)"comedy", min = (double?)null, max = (double?)null },
            new { profession = "actor", attribute = "height", value = (string?)null, min = (double?)170, max = (double?)175 }
        };
        var json = JsonSerializer.Serialize(filters);
        var result = await GetJsonAsync(client, $"/api/people/search?filters={Uri.EscapeDataString(json)}");
        Assert.Equal(1, result.GetProperty("total").GetInt32());
        Assert.Equal(matching.GetProperty("id").GetInt32(), result.GetProperty("items")[0].GetProperty("id").GetInt32());

        var invalid = await client.GetAsync("/api/people?filters=%5Bnot-json%5D");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task LinkImage_UploadsServesReplacesAndClearsImage()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var type = await PostAsync(client, "/api/link-types", new { name = "Article" });
        var linkId = await CreateLinkAsync(client, type.GetProperty("id").GetInt32(),
            "https://example.com/cover", "Link with cover");

        using var invalidForm = new MultipartFormDataContent();
        invalidForm.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("not an image")), "image", "notes.txt");
        var invalidFile = await client.PostAsync($"/api/links/{linkId}/image", invalidForm);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalidFile.StatusCode);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]), "image", "cover.png");
        var uploaded = await client.PostAsync($"/api/links/{linkId}/image", form);
        Assert.True(uploaded.IsSuccessStatusCode, await uploaded.Content.ReadAsStringAsync());
        var body = await GetJsonAsync(uploaded);
        var path = body.GetProperty("imagePath").GetString();
        Assert.NotNull(path);
        Assert.StartsWith("/uploads/", path);
        Assert.EndsWith(".png", path);
        Assert.True((await client.GetAsync(path)).IsSuccessStatusCode);
        Assert.Equal(path, (await GetJsonAsync(client, $"/api/links/{linkId}")).GetProperty("imagePath").GetString());

        var invalidUrl = await client.PostAsJsonAsync($"/api/links/{linkId}/image-url", new { url = "ftp://example.com/cover.jpg" });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalidUrl.StatusCode);

        var url = "https://cdn.example.com/covers/link.jpg";
        var withUrl = await PostAsync(client, $"/api/links/{linkId}/image-url", new { url });
        Assert.Equal(url, withUrl.GetProperty("imagePath").GetString());
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);

        var cleared = await client.DeleteAsync($"/api/links/{linkId}/image");
        Assert.Equal(System.Net.HttpStatusCode.NoContent, cleared.StatusCode);
        var afterClear = await GetJsonAsync(client, $"/api/links/{linkId}");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, afterClear.GetProperty("imagePath").ValueKind);

        using var secondForm = new MultipartFormDataContent();
        secondForm.Add(new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]), "image", "second.png");
        var secondUpload = await client.PostAsync($"/api/links/{linkId}/image", secondForm);
        Assert.True(secondUpload.IsSuccessStatusCode, await secondUpload.Content.ReadAsStringAsync());
        var secondPath = (await GetJsonAsync(secondUpload)).GetProperty("imagePath").GetString();
        Assert.NotNull(secondPath);

        await client.DeleteAsync($"/api/links/{linkId}");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync(secondPath)).StatusCode);
    }

    [Fact]
    public async Task PersonAvatarUrl_SetsValidatesAndClearsPhoto()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        var person = await PostAsync(client, "/api/people", new
        {
            firstName = "Ada",
            lastName = "Lovelace", gender = "unspecified",
            bio = (string?)null,
            tagIds = Array.Empty<int>()
        });
        var personId = person.GetProperty("id").GetInt32();

        var invalid = await client.PostAsJsonAsync($"/api/people/{personId}/photo-url", new
        {
            url = "ftp://example.com/avatar.png"
        });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalid.StatusCode);

        var url = "https://cdn.example.com/avatars/ada.png?size=128";
        var saved = await PostAsync(client, $"/api/people/{personId}/photo-url", new { url });
        Assert.Equal(url, saved.GetProperty("photoPath").GetString());

        var fetched = await GetJsonAsync(client, $"/api/people/{personId}");
        Assert.Equal(url, fetched.GetProperty("photoPath").GetString());

        var cleared = await client.DeleteAsync($"/api/people/{personId}/photo");
        Assert.Equal(System.Net.HttpStatusCode.NoContent, cleared.StatusCode);
        var afterClear = await GetJsonAsync(client, $"/api/people/{personId}");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, afterClear.GetProperty("photoPath").ValueKind);
    }

    private static async Task<Dictionary<string, Dictionary<string, string>>> BuildProfessionsAsync(
        HttpClient client,
        params (string Profession, (string Key, string Value)[] Attributes)[] professions)
    {
        var schemas = await GetJsonAsync(client, "/api/professions");
        var result = new Dictionary<string, Dictionary<string, string>>();
        foreach (var (profession, attributes) in professions)
        {
            var values = new Dictionary<string, string>();
            if (schemas.TryGetProperty(profession, out var required))
            {
                foreach (var item in required.EnumerateArray())
                {
                    values[item.GetString()!] = "test";
                }
            }
            foreach (var (key, value) in attributes)
            {
                values[key] = value;
            }
            result[profession] = values;
        }
        return result;
    }

    private static async Task<int> CreateLinkAsync(
        HttpClient client,
        int typeId,
        string url,
        string title,
        int[]? tagIds = null,
        int[]? personIds = null,
        int[]? topicIds = null)
    {
        var link = await PostAsync(client, "/api/links", new
        {
            url,
            title,
            description = "Description",
            linkTypeId = typeId,
            tagIds = tagIds ?? Array.Empty<int>(),
            personIds = personIds ?? Array.Empty<int>(),
            topicIds = topicIds ?? Array.Empty<int>()
        });
        return link.GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await GetJsonAsync(response);
    }

    private static async Task<JsonElement> PatchAsync(HttpClient client, string url, object body)
    {
        var response = await client.PatchAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await GetJsonAsync(response);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await GetJsonAsync(response);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }
}
