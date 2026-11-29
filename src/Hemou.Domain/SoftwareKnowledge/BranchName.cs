namespace Hemou.Domain.SoftwareKnowledge;

public sealed record BranchName
{
    private BranchName(string value) => Value = value;

    public string Value { get; }

    public static BranchName Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("BranchName cannot be empty.", nameof(value));

        var trimmed = value.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Any(char.IsWhiteSpace) ||
            trimmed.Any(char.IsControl) ||
            trimmed.StartsWith('-') ||
            trimmed.EndsWith('/'))
        {
            throw new ArgumentException("BranchName contains invalid characters or sequences.", nameof(value));
        }

        return new BranchName(trimmed);
    }

    public override string ToString() => Value;
}
