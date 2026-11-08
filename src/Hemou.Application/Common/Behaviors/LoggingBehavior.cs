using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Common.Behaviors;

public sealed class LoggingBehavior<TMessage, TResponse>(ILogger<LoggingBehavior<TMessage, TResponse>> logger)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        var messageName = typeof(TMessage).Name;
        logger.LogDebug("Handling {MessageName}", messageName);

        var response = await next(message, cancellationToken);

        logger.LogDebug("Handled {MessageName}", messageName);
        return response;
    }
}
