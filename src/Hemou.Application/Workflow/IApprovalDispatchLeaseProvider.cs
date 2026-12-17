using Hemou.Domain.Workflow;

namespace Hemou.Application.Workflow;

public interface IApprovalDispatchLeaseProvider
{
    Task<ApprovalDispatchLeaseAcquisitionResult> TryAcquireAsync(
        ApprovalId approvalId,
        CancellationToken cancellationToken = default);
}
