using Hemou.Domain.Workflow;

namespace Hemou.Application.Workflow;

public interface IApprovalDispatchLeaseProvider
{
    Task<IAsyncDisposable?> TryAcquireAsync(
        ApprovalId approvalId,
        CancellationToken cancellationToken = default);
}
