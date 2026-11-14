namespace Hemou.Domain.Knowledge.Revisions;

public sealed record RevisionLabel
{
    public RevisionLabel(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value.Trim().ToUpperInvariant();
    }

    public string Value { get; }

    public override string ToString() => Value;
}
