namespace Hemou.Domain.Workflow;

public enum ApprovalStatus
{
    Pending = 0,
    ReconfirmationRequired = 1,
    DispatchPending = 2,
    AwaitingReauthorization = 3,
    Executed = 4,
    Rejected = 5,
    Expired = 6,
    Failed = 7
}
