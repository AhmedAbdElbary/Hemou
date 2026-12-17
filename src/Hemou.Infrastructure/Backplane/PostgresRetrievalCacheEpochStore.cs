using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Backplane;

public sealed class PostgresRetrievalCacheEpochStore(
    NpgsqlDataSource dataSource,
    IOptions<PostgresBackplaneOptions> options,
    ILogger<PostgresRetrievalCacheEpochStore> logger) : IRetrievalCacheEpochStore
{
    private const string SelectEpochSql = "SELECT epoch FROM hemou_meta.retrieval_cache_state WHERE id = 1;";

    private const string AdvanceEpochSql = """
        INSERT INTO hemou_meta.retrieval_cache_state (id, epoch, updated_at)
        VALUES (1, 2, now())
        ON CONFLICT (id) DO UPDATE
        SET epoch = hemou_meta.retrieval_cache_state.epoch + 1,
            updated_at = now()
        RETURNING epoch;
        """;

    public long? ReadCommittedEpoch()
    {
        try
        {
            using var connection = dataSource.OpenConnection();
            using var cmd = new NpgsqlCommand(SelectEpochSql, connection)
            {
                CommandTimeout = 5
            };
            var scalar = cmd.ExecuteScalar();
            return scalar is long epoch ? epoch : scalar is null or DBNull ? 1L : Convert.ToInt64(scalar);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read authoritative retrieval cache epoch from PostgreSQL; failing closed.");
            return null;
        }
    }

    public async Task<long?> ReadCommittedEpochAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var cmd = new NpgsqlCommand(SelectEpochSql, connection)
            {
                CommandTimeout = 5
            };
            var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
            return scalar is long epoch ? epoch : scalar is null or DBNull ? 1L : Convert.ToInt64(scalar);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read authoritative retrieval cache epoch from PostgreSQL; failing closed.");
            return null;
        }
    }

    public async Task<long?> AdvanceEpochAndNotifyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        var epoch = await ExecuteAdvanceAndNotifyAsync(
            connection,
            transaction,
            options.Value.Enabled,
            reason,
            cancellationToken);
        return epoch;
    }

    public async Task<long?> AdvanceEpochAndNotifyAsync(
        string reason,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var epoch = await ExecuteAdvanceAndNotifyAsync(
                connection,
                transaction,
                options.Value.Enabled,
                reason,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return epoch;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to advance retrieval cache epoch for '{Reason}'.", reason);
            return null;
        }
    }

    private static async Task<long> ExecuteAdvanceAndNotifyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        bool notifyEnabled,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var advanceCmd = new NpgsqlCommand(AdvanceEpochSql, connection, transaction);
        var scalar = await advanceCmd.ExecuteScalarAsync(cancellationToken);
        var epoch = Convert.ToInt64(scalar);

        if (notifyEnabled)
        {
            await using var notifyCmd = new NpgsqlCommand(
                "SELECT pg_notify(@Channel, @Payload);",
                connection,
                transaction);
            notifyCmd.Parameters.AddWithValue("Channel", PostgresBackplaneChannels.CacheEpoch);
            notifyCmd.Parameters.AddWithValue("Payload", $"{epoch}:{reason}");
            await notifyCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        return epoch;
    }
}
