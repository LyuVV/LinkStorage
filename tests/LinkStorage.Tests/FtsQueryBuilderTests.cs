using LinkStorage.Web.Search;
using LinkStorage.Web.Services;

namespace LinkStorage.Tests;

public class FtsQueryBuilderTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!! ???")]
    public void Build_ReturnsEmptyExpression_WhenNoSearchableTerms(string? input)
    {
        Assert.Equal(string.Empty, FtsQueryBuilder.Build(input));
    }

    [Fact]
    public void Build_QuotesAndJoinsTermsWithAnd()
    {
        var expression = FtsQueryBuilder.Build("sqlite \"fts5\"; <b>topics</b>");

        Assert.Equal("\"sqlite\" AND \"fts5\" AND \"b\" AND \"topics\" AND \"b\"", expression);
    }

    [Fact]
    public void Build_NeutralizesFtsOperators()
    {
        var expression = FtsQueryBuilder.Build("' OR 1=1 --");

        Assert.Equal("\"OR\" AND \"1\" AND \"1\"", expression);
    }

    [Fact]
    public void Build_LimitsTermCount()
    {
        var expression = FtsQueryBuilder.Build(string.Join(' ', Enumerable.Range(1, 15).Select(x => $"term{x}")));

        Assert.Equal(10, expression.Split(" AND ").Length);
    }
}

public class IdListParserTests
{
    [Fact]
    public void Parse_SplitsAndDeduplicatesIds()
    {
        Assert.Equal([1, 2, 3], IdListParser.Parse("1,2; 3,abc,-4,2"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0, -1, nope")]
    public void Parse_ReturnsEmptyArray_WhenNothingValid(string? value)
    {
        Assert.Empty(IdListParser.Parse(value));
    }
}

public class HashtagParserTests
{
    [Fact]
    public void Parse_ExtractsUnicodeTagsAndDeduplicatesCaseInsensitively()
    {
        var tags = HashtagParser.Parse("See #SQLite and #sqlite-guide", "#Еще_тег #SQLITE");

        Assert.Equal(["SQLite", "Еще_тег"], tags);
    }

    [Fact]
    public void Parse_IgnoresUrlFragmentsAndHashInsideWords()
    {
        var tags = HashtagParser.Parse("https://example.com/#foo note#bar # #123");

        Assert.Equal(["123"], tags);
    }

    [Fact]
    public void Parse_LimitsTagLength()
    {
        var tags = HashtagParser.Parse($"#{new string('a', 60)}");

        Assert.Equal([new string('a', 50)], tags);
    }
}

public class UrlValidatorTests
{
    [Fact]
    public void TryNormalize_TrimsValidHttpUrl()
    {
        Assert.True(UrlValidator.TryNormalize("  https://example.com/avatar.png  ", 300, out var url));
        Assert.Equal("https://example.com/avatar.png", url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ftp://example.com/avatar.png")]
    [InlineData("not a url")]
    public void TryNormalize_RejectsInvalidUrl(string? value)
    {
        Assert.False(UrlValidator.TryNormalize(value, 300, out _));
    }

    [Fact]
    public void TryNormalize_RejectsUrlLongerThanLimit()
    {
        Assert.False(UrlValidator.TryNormalize($"https://example.com/{new string('a', 290)}", 300, out _));
    }
}
