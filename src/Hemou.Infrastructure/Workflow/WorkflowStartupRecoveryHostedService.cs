using System.Net.Sockets;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Workflow;

public sealed class WorkflowStartupRecoveryHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<WorkflowStartupRecoveryHostedService> logger,
    IOptions<RuntimeOptions>? runtimeOptions = null,
    IOptions<WorkflowsOptions>? workflowsOptions = null,
    TimeProvider? timeProvider = null) : IHostedService
{
    private const string RestartPauseReason =
        "API restarted while dispatch was pending; approver reauthorization required.";

    private const string StaleDispatchPauseReason =
        "Dispatch remained pending past the stale dispatch timeout; approver reauthorization required.";

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var role = runtimeOptions?.Value.Role ?? RuntimeRole.All;
            var staleTimeoutSeconds = Math.Max(
                1,
                workflowsOptions?.Value.StaleDispatchTimeoutSeconds ?? 120);
            TimeSpan? staleThreshold = role == RuntimeRole.All
                ? null
                : TimeSpan.FromSeconds(staleTimeoutSeconds);
            var pauseReason = role == RuntimeRole.All
                ? RestartPauseReason
                : StaleDispatchPauseReason;
            var now = Clock.GetUtcNow();

            await WorkflowRecoveryOperations.RecoverDispatchPendingAsync(
                scopeFactory,
                now,
                staleThreshold,
                pauseReason,
                logger,
                cancellationToken,
                Clock);

            await WorkflowRecoveryOperations.FinalizeStrandedExecutedRunsAsync(
                scopeFactory,
                now,
                logger,
                cancellationToken);
        }
        catch (Exception ex) when (ex is NpgsqlException or SocketException || ex.InnerException is NpgsqlException or SocketException)
        {
            logger.LogWarning(ex, "Skipping workflow startup recovery because the database is unreachable.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
