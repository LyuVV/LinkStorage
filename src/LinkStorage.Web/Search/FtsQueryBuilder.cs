using System.Text.RegularExpressions;

namespace LinkStorage.Web.Search;

/// <summary>Builds a safe FTS5 MATCH expression from free-form user input.</summary>
public static partial class FtsQueryBuilder
{
    [GeneratedRegex(@"[\p{L}\p{N}_]+")]
    private static partial Regex TermRegex();

    public static string Build(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var terms = TermRegex().Matches(input)
            .Take(10)
            .Select(match => $"\"{match.Value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"")
            .ToArray();

        return string.Join(" AND ", terms);
    }
}
