using Hemou.Application.Common;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Backplane;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Workflow;

public sealed class ApprovalExpirySweepService(
    IServiceScopeFactory scopeFactory,
    IOptions<WorkflowsOptions> options,
    ILogger<ApprovalExpirySweepService> logger,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private const string StaleDispatchPauseReason =
        "Dispatch remained pending past the stale dispatch timeout; approver reauthorization required.";

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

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
        var now = Clock.GetUtcNow();
        var expiredCount = 0;

        ApprovalId[] candidateIds;
        using (var listScope = scopeFactory.CreateScope())
        {
            var listRepo = listScope.ServiceProvider.GetService<IApprovalRequestRepository>();
            if (listRepo is null)
                return 0;

            var candidates = new List<ApprovalRequest>();
            candidates.AddRange(await listRepo.ListByStatusAsync(ApprovalStatus.Pending, cancellationToken));
            candidates.AddRange(await listRepo.ListByStatusAsync(ApprovalStatus.ReconfirmationRequired, cancellationToken));
            candidates.AddRange((await listRepo.ListByStatusAsync(ApprovalStatus.AwaitingReauthorization, cancellationToken))
                .Where(a => a.DispatchAttemptedAtUtc is null));

            candidateIds = candidates
                .Where(a => now >= a.ExpiresAtUtc)
                .Select(a => a.Id)
                .ToArray();
        }

        foreach (var approvalId in candidateIds)
        {
            using var itemScope = scopeFactory.CreateScope();
            var repo = itemScope.ServiceProvider.GetService<IApprovalRequestRepository>();
            if (repo is null)
                break;

            var transitionNow = Clock.GetUtcNow();
            var approval = await repo.GetByIdAsync(approvalId, cancellationToken);
            if (approval is null || transitionNow < approval.ExpiresAtUtc)
                continue;

            var isExpirable = approval.Status is ApprovalStatus.Pending or ApprovalStatus.ReconfirmationRequired ||
                              (approval.Status == ApprovalStatus.AwaitingReauthorization && approval.DispatchAttemptedAtUtc is null);
            if (!isExpirable)
                continue;

            var unitOfWork = itemScope.ServiceProvider.GetService<IUnitOfWork>();
            var backplaneNotifier = itemScope.ServiceProvider.GetService<IPostgresBackplaneNotifier>();
            var backplaneInstanceId = itemScope.ServiceProvider.GetService<BackplaneInstanceId>();
            var payload = backplaneInstanceId is null
                ? approval.Id.Value.ToString("D")
                : $"{approval.Id.Value:D}|{backplaneInstanceId.Value}";

            approval.MarkExpired(transitionNow);
            try
            {
                if (unitOfWork is not null)
                {
                    await unitOfWork.BeginAsync(cancellationToken);
                    try
                    {
                        await repo.UpdateAsync(approval, cancellationToken);
                        if (backplaneNotifier is not null)
                        {
                            await backplaneNotifier.NotifyAsync(
                                PostgresBackplaneChannels.ApprovalEvents,
                                payload,
                                cancellationToken);
                        }

                        await unitOfWork.CommitAsync(cancellationToken);
                    }
                    catch
                    {
                        await unitOfWork.RollbackAsync(CancellationToken.None);
                        throw;
                    }
                }
                else
                {
                    await repo.UpdateAsync(approval, cancellationToken);
                    if (backplaneNotifier is not null)
                    {
                        await backplaneNotifier.NotifyAsync(
                            PostgresBackplaneChannels.ApprovalEvents,
                            payload,
                            cancellationToken);
                    }
                }
            }
            catch (ConcurrencyConflictException ex)
            {
                logger.LogDebug(
                    ex,
                    "Skipped expiring approval {ApprovalId} because it was updated concurrently.",
                    approval.Id.Value);
                continue;
            }

            expiredCount++;
            var broadcaster = itemScope.ServiceProvider.GetService<IApprovalEventBroadcaster>();
            broadcaster?.Publish(new ApprovalStatusChangedEvent(
                $"{approval.Id.Value:N}:{approval.RowVersion}",
                approval.Id.Value,
                approval.WorkflowRunId.Value,
                approval.ToolName,
                approval.TargetResource,
                approval.Status.ToString(),
                approval.RequesterPrincipal.ToString(),
                approval.InvolvedDocumentIds,
                transitionNow));
        }

        var staleThreshold = TimeSpan.FromSeconds(Math.Max(1, options.Value.StaleDispatchTimeoutSeconds));
        await WorkflowRecoveryOperations.RecoverDispatchPendingAsync(
            scopeFactory,
            now,
            staleThreshold,
            StaleDispatchPauseReason,
            logger,
            cancellationToken,
            Clock);

        await WorkflowRecoveryOperations.FinalizeStrandedExecutedRunsAsync(
            scopeFactory,
            now,
            logger,
            cancellationToken);

        return expiredCount;
    }
}
