using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;

namespace Hemou.Infrastructure.Caching;

public sealed class RetrievalCacheBackplaneHandler(
    IRetrievalCache retrievalCache) : IPostgresBackplaneChannelHandler
{
    public string Channel => PostgresBackplaneChannels.CacheEpoch;

    public Task HandleNotificationAsync(string payload, CancellationToken cancellationToken)
    {
        if (retrievalCache is AclAwareRetrievalCache aclCache &&
            TryParseEpoch(payload, out var notifiedEpoch))
        {
            aclCache.InvalidateOlderThan(notifiedEpoch);
            return Task.CompletedTask;
        }

        retrievalCache.InvalidateAll();
        return Task.CompletedTask;
    }

    public Task OnReconnectedAsync(CancellationToken cancellationToken)
    {
        retrievalCache.InvalidateAll();
        return Task.CompletedTask;
    }

    private static bool TryParseEpoch(string? payload, out long epoch)
    {
        epoch = 0;
        if (string.IsNullOrWhiteSpace(payload))
            return false;

        var trimmed = payload.Trim();
        var sep = trimmed.IndexOf(':');
        var token = sep >= 0 ? trimmed[..sep] : trimmed;
        return long.TryParse(token, out epoch) && epoch > 0;
    }
}
