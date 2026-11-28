namespace Hemou.Application.Common;

public interface IIntegrationEventOutbox
{
    /// <summary>
    /// Buffers an integration event to be flushed into <c>hemou_meta.outbox_messages</c>
    /// inside the active <see cref="IUnitOfWork"/> transaction before commit.
    /// Callers outside an active <see cref="IUnitOfWork"/> transaction must use
    /// <see cref="PersistImmediateAsync"/> instead; disposing a scope with undrained
    /// buffered events throws <see cref="InvalidOperationException"/>.
    /// </summary>
    void Enqueue(IIntegrationEvent integrationEvent);
    IReadOnlyList<IIntegrationEvent> Drain();
    Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default);
}
