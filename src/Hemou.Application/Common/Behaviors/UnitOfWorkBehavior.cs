using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Application.Common.Behaviors;

public sealed class UnitOfWorkBehavior<TMessage, TResponse>(IServiceProvider serviceProvider)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        if (message is not ITransactionalCommand)
            return await next(message, cancellationToken);

        var unitOfWork = serviceProvider.GetRequiredService<IUnitOfWork>();
        await unitOfWork.BeginAsync(cancellationToken);

        TResponse response;
        try
        {
            response = await next(message, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }

        var events = unitOfWork.CollectAndClearDomainEvents();
        if (events.Count > 0)
        {
            var dispatcher = serviceProvider.GetRequiredService<IDomainEventDispatcher>();
            await dispatcher.DispatchAsync(events, cancellationToken);
        }

        return response;
    }
}
