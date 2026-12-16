using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;

namespace Hemou.Infrastructure.Caching;

public sealed class RetrievalCacheBackplaneHandler(
    IRetrievalCache retrievalCache) : IPostgresBackplaneChannelHandler
{
    public string Channel => PostgresBackplaneChannels.CacheEpoch;

    public Task HandleNotificationAsync(string payload, CancellationToken cancellationToken)
    {
        retrievalCache.InvalidateAll();
        return Task.CompletedTask;
    }

    public Task OnReconnectedAsync(CancellationToken cancellationToken)
    {
        retrievalCache.InvalidateAll();
        return Task.CompletedTask;
    }
}
