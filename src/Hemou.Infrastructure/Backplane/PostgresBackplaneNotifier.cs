using System.Data;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Backplane;

public sealed class PostgresBackplaneNotifier(
    NpgsqlDataSource dataSource,
    IDbSession dbSession,
    IOptions<PostgresBackplaneOptions> options,
    ILogger<PostgresBackplaneNotifier> logger) : IPostgresBackplaneNotifier
{
    public async Task NotifyAsync(
        string channel,
        string payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);
        ArgumentNullException.ThrowIfNull(payload);

        if (!options.Value.Enabled)
            return;

        if (dbSession.Connection is { State: ConnectionState.Open } activeConnection &&
            dbSession.Transaction is { } activeTransaction)
        {
            await ExecuteNotifyAsync(activeConnection, activeTransaction, channel, payload, cancellationToken);
            return;
        }

        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await ExecuteNotifyAsync(connection, transaction: null, channel, payload, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to publish PostgreSQL NOTIFY on channel '{Channel}'.",
                channel);
        }
    }

    private static async Task ExecuteNotifyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string channel,
        string payload,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT pg_notify(@Channel, @Payload);",
            connection,
            transaction);
        cmd.Parameters.AddWithValue("Channel", channel);
        cmd.Parameters.AddWithValue("Payload", payload);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
