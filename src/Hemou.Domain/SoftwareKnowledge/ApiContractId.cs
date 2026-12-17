namespace Hemou.Domain.SoftwareKnowledge;

public readonly record struct ApiContractId
{
    public ApiContractId(Guid value)
    {
        if (value == Guid.Empty)
            throw new ArgumentException("ApiContractId cannot be empty.", nameof(value));

        Value = value;
    }

    public Guid Value { get; }

    public static ApiContractId New() => new(Guid.NewGuid());

    public static ApiContractId From(Guid value) => new(value);

    public override string ToString() => Value.ToString();
}