namespace Hemou.Domain.Workflow;

public sealed record IdempotencyKey
{
    public IdempotencyKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("IdempotencyKey cannot be empty.", nameof(value));

        var trimmed = value.Trim();
        if (trimmed.Length > 128)
            throw new ArgumentException("IdempotencyKey cannot exceed 128 characters.", nameof(value));

        Value = trimmed;
    }

    public string Value { get; }

    public static IdempotencyKey New() => new($"idem-{Guid.NewGuid():N}");

    public override string ToString() => Value;
}
