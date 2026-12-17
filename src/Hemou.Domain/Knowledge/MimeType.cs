namespace Hemou.Domain.Knowledge;

public sealed record MimeType
{
    private MimeType(string value) => Value = value;

    public string Value { get; }

    public static MimeType Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("MimeType cannot be empty.", nameof(value));

        return new MimeType(value.Trim().ToLowerInvariant());
    }

    public override string ToString() => Value;
}
