namespace Hemou.Infrastructure.Outbox;

public interface IOutboxConsumer
{
    string ConsumerName { get; }
    Task ConsumeAsync(OutboxMessageRecord message, CancellationToken cancellationToken = default);
}
