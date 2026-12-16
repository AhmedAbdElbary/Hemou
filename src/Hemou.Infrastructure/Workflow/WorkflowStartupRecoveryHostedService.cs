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
            if (pending.Count > 0)
            {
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

            var runRepo = scope.ServiceProvider.GetService<IWorkflowRunRepository>();
            var runner = scope.ServiceProvider.GetService<IWorkflowRunner>();
            if (runRepo is not null && runner is not null)
            {
                var executed = await repo.ListByStatusAsync(ApprovalStatus.Executed, cancellationToken);
                foreach (var approval in executed)
                {
                    var run = await runRepo.GetByIdAsync(approval.WorkflowRunId, cancellationToken);
                    if (run is null || run.Status is not (WorkflowStatus.WaitingForApproval or WorkflowStatus.Running))
                        continue;

                    var now = DateTimeOffset.UtcNow;
                    var finalState = await runner.ResumeAndCompleteAsync(run, "{}", cancellationToken);
                    if (run.Status == WorkflowStatus.WaitingForApproval)
                        run.Resume(now);

                    run.Complete(finalState, now);
                    await runRepo.UpdateAsync(run, cancellationToken);
                    logger.LogInformation("Finalized stranded WorkflowRun {WorkflowRunId} for already-executed Approval {ApprovalId}.", run.Id.Value, approval.Id.Value);
                }
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or SocketException || ex.InnerException is NpgsqlException or SocketException)
        {
            logger.LogWarning(ex, "Skipping workflow startup recovery because the database is unreachable.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
