using System.Net.Sockets;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Hemou.Infrastructure.Workflow;

public sealed class WorkflowStartupRecoveryHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<WorkflowStartupRecoveryHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetService<IApprovalRequestRepository>();
            if (repo is null)
                return;

            var pending = await repo.ListByStatusAsync(ApprovalStatus.DispatchPending, cancellationToken);
            if (pending.Count == 0)
                return;

            var broadcaster = scope.ServiceProvider.GetService<IApprovalEventBroadcaster>();
            var now = DateTimeOffset.UtcNow;

            foreach (var approval in pending)
            {
                approval.PauseForReauthorization(
                    "API restarted while dispatch was pending; approver reauthorization required.",
                    now);
                await repo.UpdateAsync(approval, cancellationToken);
                broadcaster?.Publish(new ApprovalStatusChangedEvent(
                    $"{approval.Id.Value:N}:{approval.RowVersion}:{now.ToUnixTimeMilliseconds()}",
                    approval.Id.Value,
                    approval.WorkflowRunId.Value,
                    approval.ToolName,
                    approval.TargetResource,
                    approval.Status.ToString(),
                    approval.RequesterPrincipal.ToString(),
                    approval.InvolvedDocumentIds,
                    now));
            }

            logger.LogInformation("Recovered {Count} DispatchPending approval request(s) to AwaitingReauthorization.", pending.Count);
        }
        catch (Exception ex) when (ex is NpgsqlException or SocketException || ex.InnerException is NpgsqlException or SocketException)
        {
            logger.LogWarning(ex, "Skipping workflow startup recovery because the database is unreachable.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
