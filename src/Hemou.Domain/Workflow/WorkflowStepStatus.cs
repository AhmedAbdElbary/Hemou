namespace Hemou.Domain.Workflow;

public enum WorkflowStepStatus
{
    Pending = 0,
    Running = 1,
    Completed = 2,
    Failed = 3,
    Skipped = 4
}
