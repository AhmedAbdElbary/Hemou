namespace Hemou.Domain.Workflow;

public readonly record struct ApprovalId(Guid Value) : IComparable<ApprovalId>
{
    public static ApprovalId New() => new(Guid.NewGuid());

    public static ApprovalId From(Guid value) =>
        value == Guid.Empty
            ? throw new ArgumentException("ApprovalId cannot be empty.", nameof(value))
            : new ApprovalId(value);

    public int CompareTo(ApprovalId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}
