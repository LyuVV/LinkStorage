using System.Text.RegularExpressions;

namespace LinkStorage.Web.Services;

public static partial class HashtagParser
{
    [GeneratedRegex(@"(?<![\p{L}\p{N}_/])#([\p{L}\p{N}_]{1,50})")]
    private static partial Regex HashtagRegex();

    public static IReadOnlyList<string> Parse(params string?[] texts)
    {
        var tags = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var text in texts)
        {
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            foreach (Match match in HashtagRegex().Matches(text))
            {
                var tag = match.Groups[1].Value;
                if (seen.Add(tag))
                {
                    tags.Add(tag);
                }
            }
        }

        return tags;
    }
}
