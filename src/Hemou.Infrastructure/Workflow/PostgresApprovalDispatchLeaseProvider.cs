using System.Security.Cryptography;
using System.Text;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Workflow;

public sealed class PostgresApprovalDispatchLeaseProvider(
    IOptions<DatabaseOptions> databaseOptions,
    ILogger<PostgresApprovalDispatchLeaseProvider> logger,
    IOptions<WorkflowsOptions>? workflowsOptions = null) : IApprovalDispatchLeaseProvider
{
    private readonly SemaphoreSlim _hostLeaseSlots = new(
        Math.Max(1, workflowsOptions?.Value.MaxConcurrentDispatchLeases ?? 16));

    public async Task<ApprovalDispatchLeaseAcquisitionResult> TryAcquireAsync(
        ApprovalId approvalId,
        CancellationToken cancellationToken = default)
    {
        var baseConnectionString = databaseOptions.Value.Hemou;
        if (string.IsNullOrWhiteSpace(baseConnectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Hemou must be configured to acquire an approval dispatch lease.");
        }

        var acquireTimeout = TimeSpan.FromSeconds(
            Math.Max(0, workflowsOptions?.Value.DispatchLeaseAcquireTimeoutSeconds ?? 2));
        if (!await _hostLeaseSlots.WaitAsync(acquireTimeout, cancellationToken))
        {
            logger.LogWarning(
                "Approval dispatch lease acquisition timed out after {TimeoutSeconds}s for {ApprovalId} because host lease concurrency cap ({Cap}) was reached.",
                acquireTimeout.TotalSeconds,
                approvalId.Value,
                Math.Max(1, workflowsOptions?.Value.MaxConcurrentDispatchLeases ?? 16));
            return ApprovalDispatchLeaseAcquisitionResult.CapacityExhausted();
        }

        var lockConnectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Pooling = false,
            KeepAlive = 15
        }.ConnectionString;

        var lockKey = ComputeLockKey(approvalId);
        var heartbeatInterval = TimeSpan.FromSeconds(
            Math.Max(1, workflowsOptions?.Value.DispatchLeaseHeartbeatIntervalSeconds ?? 5));
        var connection = new NpgsqlConnection(lockConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);

            await using (var timeoutCmd = new NpgsqlCommand("SET idle_session_timeout = 0;", connection))
            {
                await timeoutCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var cmd = new NpgsqlCommand(
                "SELECT pg_try_advisory_lock(@LockKey);",
                connection);
            cmd.Parameters.AddWithValue("LockKey", lockKey);

            var acquired = await cmd.ExecuteScalarAsync(cancellationToken) is true;
            if (!acquired)
            {
                await connection.DisposeAsync();
                _hostLeaseSlots.Release();
                return ApprovalDispatchLeaseAcquisitionResult.AlreadyDispatched();
            }

            var lease = new PostgresApprovalDispatchLease(
                connection,
                lockKey,
                _hostLeaseSlots,
                heartbeatInterval,
                logger);
            return ApprovalDispatchLeaseAcquisitionResult.Acquired(lease);
        }
        catch
        {
            await connection.DisposeAsync();
            _hostLeaseSlots.Release();
            throw;
        }
    }

    private static long ComputeLockKey(ApprovalId approvalId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"hemou:workflow:approval-dispatch:{approvalId.Value:N}"));
        return BitConverter.ToInt64(hash, 0);
    }
}
