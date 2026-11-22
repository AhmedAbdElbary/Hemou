namespace Hemou.Application.Workflow;

public interface IApprovalEventBroadcaster
{
    void Publish(ApprovalStatusChangedEvent evt);

    IAsyncEnumerable<ApprovalStatusChangedEvent> SubscribeAsync(
        string? lastEventId,
        CancellationToken cancellationToken);
}
