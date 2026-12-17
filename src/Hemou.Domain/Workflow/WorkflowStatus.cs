namespace Hemou.Domain.Workflow;

public enum WorkflowStatus
{
    Running = 0,
    WaitingForApproval = 1,
    Completed = 2,
    Failed = 3,
    Cancelled = 4
}
