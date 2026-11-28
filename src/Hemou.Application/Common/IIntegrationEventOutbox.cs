namespace Hemou.Application.Common;

public interface IIntegrationEventOutbox
{
    void Enqueue(IIntegrationEvent integrationEvent);
    IReadOnlyList<IIntegrationEvent> Drain();
    Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default);
}
