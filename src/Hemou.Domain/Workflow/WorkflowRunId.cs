namespace Hemou.Domain.Workflow;

public readonly record struct WorkflowRunId(Guid Value)
{
    public static WorkflowRunId New() => new(Guid.NewGuid());

    public static WorkflowRunId From(Guid value) =>
        value == Guid.Empty
            ? throw new ArgumentException("WorkflowRunId cannot be empty.", nameof(value))
            : new WorkflowRunId(value);

    public override string ToString() => Value.ToString();
}
