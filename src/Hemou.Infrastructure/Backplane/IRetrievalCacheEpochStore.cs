using Npgsql;

namespace Hemou.Infrastructure.Backplane;

public interface IRetrievalCacheEpochStore
{
    long? ReadCommittedEpoch();

    Task<long?> ReadCommittedEpochAsync(CancellationToken cancellationToken = default);

    Task<long?> AdvanceEpochAndNotifyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string reason,
        CancellationToken cancellationToken = default);

    Task<long?> AdvanceEpochAndNotifyAsync(
        string reason,
        CancellationToken cancellationToken = default);
}
