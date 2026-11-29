namespace Hemou.Domain.SoftwareKnowledge;

public sealed record RelativePath
{
    private RelativePath(string value) => Value = value;

    public string Value { get; }

    public static RelativePath Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("RelativePath cannot be empty.", nameof(value));

        if (value.Contains('\0', StringComparison.Ordinal))
            throw new ArgumentException("RelativePath cannot contain NUL characters.", nameof(value));

        var normalized = value.Trim().Replace('\\', '/');

        if (normalized.StartsWith('/') || Path.IsPathRooted(normalized) ||
            (normalized.Length >= 2 && char.IsLetter(normalized[0]) && normalized[1] == ':'))
        {
            throw new ArgumentException("RelativePath must be relative, not absolute.", nameof(value));
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            throw new ArgumentException("RelativePath cannot be empty.", nameof(value));

        foreach (var segment in segments)
        {
            if (segment is "." or "..")
                throw new ArgumentException("RelativePath cannot contain '.' or '..' traversal segments.", nameof(value));
        }

        return new RelativePath(string.Join('/', segments));
    }

    public override string ToString() => Value;
}
