namespace Hemou.Domain.SoftwareKnowledge;

public readonly record struct RepoId
{
    public RepoId(Guid value)
    {
        if (value == Guid.Empty)
            throw new ArgumentException("RepoId cannot be empty.", nameof(value));

        Value = value;
    }

    public Guid Value { get; }

    public static RepoId New() => new(Guid.NewGuid());

    public static RepoId From(Guid value) => new(value);

    public override string ToString() => Value.ToString();
}
