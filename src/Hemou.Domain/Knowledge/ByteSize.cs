namespace Hemou.Domain.Knowledge;

public sealed record ByteSize
{
    private ByteSize(long value) => Value = value;

    public long Value { get; }

    public static ByteSize From(long value)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "ByteSize cannot be negative.");

        return new ByteSize(value);
    }

    public override string ToString() => Value.ToString();
}
