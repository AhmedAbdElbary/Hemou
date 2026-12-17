using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Common;

public sealed class DomainEventLoggingNotificationHandler(
    ILogger<DomainEventLoggingNotificationHandler> logger)
    : INotificationHandler<DomainEventNotification>
{
    public ValueTask Handle(DomainEventNotification notification, CancellationToken cancellationToken)
    {
        logger.LogDebug("Dispatched domain event {DomainEventType}", notification.DomainEvent.GetType().Name);
        return ValueTask.CompletedTask;
    }
}
