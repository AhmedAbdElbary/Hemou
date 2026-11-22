using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed class WorkflowStep : Entity<Guid>
{
    private WorkflowStep()
        : base(Guid.Empty)
    {
    }

    public WorkflowStep(Guid id, int ordinal, string stepName, WorkflowStepStatus status, string summaryJson, DateTimeOffset createdAtUtc)
        : base(id == Guid.Empty ? throw new ArgumentException("Step id cannot be empty.", nameof(id)) : id)
    {
        if (ordinal < 0)
            throw new ArgumentOutOfRangeException(nameof(ordinal), "Ordinal cannot be negative.");
        if (string.IsNullOrWhiteSpace(stepName))
            throw new ArgumentException("Step name cannot be empty.", nameof(stepName));

        Ordinal = ordinal;
        StepName = stepName.Trim();
        Status = status;
        SummaryJson = string.IsNullOrWhiteSpace(summaryJson) ? "{}" : summaryJson;
        CreatedAtUtc = createdAtUtc;
    }

    public int Ordinal { get; private set; }
    public string StepName { get; private set; } = string.Empty;
    public WorkflowStepStatus Status { get; private set; }
    public string SummaryJson { get; private set; } = "{}";
    public DateTimeOffset CreatedAtUtc { get; private set; }

    public void UpdateStatus(WorkflowStepStatus status, string? summaryJson = null)
    {
        Status = status;
        if (!string.IsNullOrWhiteSpace(summaryJson))
            SummaryJson = summaryJson;
    }
}
