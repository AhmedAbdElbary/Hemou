using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Workflow;

public sealed class ApprovalExpirySweepService(
    IServiceScopeFactory scopeFactory,
    IOptions<WorkflowsOptions> options,
    ILogger<ApprovalExpirySweepService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(5, options.Value.ExpirySweepIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Approval expiry sweep iteration failed.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }

    public async Task<int> SweepOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetService<IApprovalRequestRepository>();
        if (repo is null)
            return 0;

        var broadcaster = scope.ServiceProvider.GetService<IApprovalEventBroadcaster>();
        var now = DateTimeOffset.UtcNow;
        var expiredCount = 0;

        var candidates = new List<ApprovalRequest>();
        candidates.AddRange(await repo.ListByStatusAsync(ApprovalStatus.Pending, cancellationToken));
        candidates.AddRange(await repo.ListByStatusAsync(ApprovalStatus.ReconfirmationRequired, cancellationToken));
        candidates.AddRange((await repo.ListByStatusAsync(ApprovalStatus.AwaitingReauthorization, cancellationToken))
            .Where(a => a.DispatchAttemptedAtUtc is null));

        foreach (var approval in candidates)
        {
            if (now < approval.ExpiresAtUtc)
                continue;

            approval.MarkExpired(now);
            await repo.UpdateAsync(approval, cancellationToken);
            expiredCount++;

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

        return expiredCount;
    }
}
