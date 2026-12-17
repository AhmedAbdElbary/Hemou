using System.Text.RegularExpressions;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed partial record CommitSha
{
    private CommitSha(string value) => Value = value;

    public string Value { get; }

    public static CommitSha Parse(string value)
    {
        if (!TryParse(value, out var sha))
            throw new ArgumentException("CommitSha must be 40 or 64 hexadecimal characters.", nameof(value));

        return sha!;
    }

    public static bool TryParse(string? value, out CommitSha? sha)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var normalized = value.Trim().ToLowerInvariant();
            if (HexShaRegex().IsMatch(normalized))
            {
                sha = new CommitSha(normalized);
                return true;
            }
        }

        sha = null;
        return false;
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[0-9a-f]{40}([0-9a-f]{24})?$")]
    private static partial Regex HexShaRegex();
}
