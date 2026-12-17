namespace Hemou.Application.Workflow.Contracts;

public sealed record WorkflowStepDto(
    Guid Id,
    int Ordinal,
    string StepName,
    string Status,
    string SummaryJson,
    DateTimeOffset CreatedAtUtc);
