namespace Hemou.Application.Workflow;

public sealed record ApprovalDispatchLeaseAcquisitionResult(
    ApprovalDispatchLeaseStatus Status,
    IApprovalDispatchLease? Lease)
{
    public bool IsAcquired => Status == ApprovalDispatchLeaseStatus.Acquired && Lease is not null;

    public static ApprovalDispatchLeaseAcquisitionResult Acquired(IApprovalDispatchLease lease) =>
        new(ApprovalDispatchLeaseStatus.Acquired, lease);

    public static ApprovalDispatchLeaseAcquisitionResult AlreadyDispatched() =>
        new(ApprovalDispatchLeaseStatus.AlreadyDispatched, null);

    public static ApprovalDispatchLeaseAcquisitionResult CapacityExhausted() =>
        new(ApprovalDispatchLeaseStatus.CapacityExhausted, null);
}
