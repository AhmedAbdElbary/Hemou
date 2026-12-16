using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Backplane;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Workflow;

public sealed class ApprovalEventsBackplaneHandler(
    IServiceScopeFactory scopeFactory,
    IApprovalEventBroadcaster broadcaster,
    BackplaneInstanceId instanceId,
    ILogger<ApprovalEventsBackplaneHandler> logger,
    TimeProvider? timeProvider = null) : IPostgresBackplaneChannelHandler
{
    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public string Channel => PostgresBackplaneChannels.ApprovalEvents;

    public async Task HandleNotificationAsync(string payload, CancellationToken cancellationToken)
    {
        if (!TryParsePayload(payload, out var approvalId, out var originInstanceId))
        {
            logger.LogWarning("Ignoring malformed approval backplane notification payload '{Payload}'.", payload);
            return;
        }

        if (!string.IsNullOrEmpty(originInstanceId) &&
            string.Equals(originInstanceId, instanceId.Value, StringComparison.Ordinal))
        {
            return;
        }

        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetService<IApprovalRequestRepository>();
        if (repo is null)
            return;

        var approval = await repo.GetByIdAsync(ApprovalId.From(approvalId), cancellationToken);
        if (approval is null)
            return;

        var occurredAt = Clock.GetUtcNow();
        broadcaster.Publish(new ApprovalStatusChangedEvent(
            $"{approval.Id.Value:N}:{approval.RowVersion}:{occurredAt.ToUnixTimeMilliseconds()}",
            approval.Id.Value,
            approval.WorkflowRunId.Value,
            approval.ToolName,
            approval.TargetResource,
            approval.Status.ToString(),
            approval.RequesterPrincipal.ToString(),
            approval.InvolvedDocumentIds,
            occurredAt));
    }

    public Task OnReconnectedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static bool TryParsePayload(string payload, out Guid approvalId, out string? originInstanceId)
    {
        approvalId = Guid.Empty;
        originInstanceId = null;

        if (string.IsNullOrWhiteSpace(payload))
            return false;

        var trimmed = payload.Trim();
        var separatorIndex = trimmed.IndexOf('|');
        if (separatorIndex < 0)
            return Guid.TryParse(trimmed, out approvalId);

        var idPart = trimmed[..separatorIndex];
        originInstanceId = trimmed[(separatorIndex + 1)..];
        return Guid.TryParse(idPart, out approvalId);
    }
}
