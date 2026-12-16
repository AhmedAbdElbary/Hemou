using System.Data;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Hemou.Infrastructure.Workflow;

internal sealed class PostgresApprovalDispatchLease(
    NpgsqlConnection connection,
    long lockKey,
    SemaphoreSlim hostLeaseSlots,
    ILogger logger) : IAsyncDisposable
{
    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            if (connection.State == ConnectionState.Open)
            {
                await using var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@LockKey);", connection);
                unlockCmd.Parameters.AddWithValue("LockKey", lockKey);
                await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to explicitly release approval dispatch advisory lock {LockKey}.", lockKey);
        }
        finally
        {
            await connection.DisposeAsync();
            hostLeaseSlots.Release();
        }
    }
}
