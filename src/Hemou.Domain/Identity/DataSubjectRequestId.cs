namespace Hemou.Domain.Identity;

public readonly record struct DataSubjectRequestId(Guid Value)
{
    public static DataSubjectRequestId New() => new(Guid.NewGuid());

    public static DataSubjectRequestId From(Guid value)
    {
        if (value == Guid.Empty)
            throw new ArgumentException("DataSubjectRequestId cannot be empty.", nameof(value));

        return new DataSubjectRequestId(value);
    }

    public override string ToString() => Value.ToString("D");
}
