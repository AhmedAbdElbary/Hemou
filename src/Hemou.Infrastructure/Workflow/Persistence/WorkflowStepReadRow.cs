namespace Hemou.Infrastructure.Workflow.Persistence;

internal sealed class WorkflowStepReadRow
{
    public Guid Id { get; init; }
    public int Ordinal { get; init; }
    public string StepName { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string SummaryJson { get; init; } = "{}";
    public DateTimeOffset CreatedAtUtc { get; init; }
}
