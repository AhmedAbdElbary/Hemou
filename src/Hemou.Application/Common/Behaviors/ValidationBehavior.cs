using Mediator;

namespace Hemou.Application.Common.Behaviors;

public sealed class ValidationBehavior<TMessage, TResponse> : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    public ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        if (message is IValidatableCommand validatable)
        {
            var errors = validatable.Validate();
            if (errors.Count > 0)
                throw new CommandValidationException(errors);
        }

        return next(message, cancellationToken);
    }
}
