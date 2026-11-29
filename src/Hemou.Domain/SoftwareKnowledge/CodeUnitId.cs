namespace Hemou.Domain.SoftwareKnowledge;

public readonly record struct CodeUnitId
{
    public CodeUnitId(Guid value)
    {
        if (value == Guid.Empty)
            throw new ArgumentException("CodeUnitId cannot be empty.", nameof(value));

        Value = value;
    }

    public Guid Value { get; }

    public static CodeUnitId New() => new(Guid.NewGuid());

    public static CodeUnitId From(Guid value) => new(value);

    public override string ToString() => Value.ToString();
}
