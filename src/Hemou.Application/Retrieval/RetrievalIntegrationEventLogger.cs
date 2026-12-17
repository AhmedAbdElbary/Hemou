using Hemou.Application.Retrieval.Contracts;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Retrieval;

public sealed class RetrievalIntegrationEventLogger(
    ILogger<RetrievalIntegrationEventLogger> logger)
    : INotificationHandler<DocumentIndexingCompleted>, INotificationHandler<DocumentRemovedFromIndex>
{
    public ValueTask Handle(DocumentIndexingCompleted notification, CancellationToken cancellationToken)
    {
        logger.LogDebug("Indexed document {DocumentId} ({ChunkCount} chunks)", notification.DocumentId, notification.ChunkCount);
        return ValueTask.CompletedTask;
    }

    public ValueTask Handle(DocumentRemovedFromIndex notification, CancellationToken cancellationToken)
    {
        logger.LogDebug("Removed document {DocumentId} from index", notification.DocumentId);
        return ValueTask.CompletedTask;
    }
}
