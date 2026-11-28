using Hemou.Application.Audit.Contracts;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Common.Behaviors;

public sealed class LoggingBehavior<TMessage, TResponse>(
    ILogger<LoggingBehavior<TMessage, TResponse>> logger,
    IPiiRedactor? piiRedactor = null)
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

        try
        {
            var response = await next(message, cancellationToken);
            logger.LogDebug("Handled {MessageName}", messageName);
            return response;
        }
        catch (Exception ex)
        {
            var safeMsg = piiRedactor is null ? ex.GetType().Name : piiRedactor.RedactText(ex.Message);
            logger.LogWarning("Failed {MessageName} with {ExceptionType}: {Message}", messageName, ex.GetType().Name, safeMsg);
            throw;
        }
    }
}
