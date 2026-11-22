namespace Hemou.Domain.Workflow;

public readonly record struct ApprovalId(Guid Value)
{
    public static ApprovalId New() => new(Guid.NewGuid());

    public static ApprovalId From(Guid value) =>
        value == Guid.Empty
            ? throw new ArgumentException("ApprovalId cannot be empty.", nameof(value))
            : new ApprovalId(value);

    public override string ToString() => Value.ToString();
}
