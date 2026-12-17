namespace Hemou.Application.Workflow;

public interface IApprovalDispatchLease : IAsyncDisposable
{
    CancellationToken LeaseLostToken { get; }

    Task<bool> VerifyStillHeldAsync(CancellationToken cancellationToken = default);
}
