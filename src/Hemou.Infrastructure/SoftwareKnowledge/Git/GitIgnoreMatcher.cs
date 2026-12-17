using System.Text.RegularExpressions;

namespace Hemou.Infrastructure.SoftwareKnowledge.Git;

public sealed class GitIgnoreMatcher
{
    private readonly List<(Regex Regex, bool IsNegated)> _rules = [];

    public GitIgnoreMatcher(IEnumerable<string> patterns)
    {
        foreach (var raw in patterns)
        {
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                continue;

            var isNegated = false;
            if (line.StartsWith('!'))
            {
                isNegated = true;
                line = line[1..].Trim();
                if (string.IsNullOrEmpty(line))
                    continue;
            }

            _rules.Add((CompileGlob(line), isNegated));
        }
    }

    public bool IsIgnored(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        var ignored = false;

        foreach (var (regex, isNegated) in _rules)
        {
            if (regex.IsMatch(normalized))
                ignored = !isNegated;
        }

        return ignored;
    }

    private static Regex CompileGlob(string pattern)
    {
        var normalized = pattern.Replace('\\', '/');
        var directoryOnly = normalized.EndsWith('/');
        normalized = normalized.TrimEnd('/');

        var anchored = normalized.StartsWith('/') || normalized.Contains('/');
        normalized = normalized.TrimStart('/');

        var regexBody = Regex.Escape(normalized)
            .Replace(@"\*\*/", "(?:.+/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal);

        string fullPattern;
        if (anchored)
        {
            fullPattern = directoryOnly
                ? $"^{regexBody}/.+$"
                : $"^{regexBody}(?:/.*)?$";
        }
        else
        {
            fullPattern = directoryOnly
                ? $"(?:^|.*/){regexBody}/.+$"
                : $"(?:^|.*/){regexBody}(?:/.*)?$";
        }

        return new Regex(fullPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);
    }
}
