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
    private const int MaxReconcileBatchSize = 256;
    private const int MaxSeenEventIds = 2_048;

    private readonly object _stateGate = new();
    private readonly HashSet<string> _seenEventIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private bool _hasConnectedOnce;
    private DateTimeOffset _lastReconciledUtc = (timeProvider ?? TimeProvider.System).GetUtcNow();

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
        var eventId = BuildDeterministicEventId(approval);
        if (!TryMarkSeen(eventId))
            return;

        broadcaster.Publish(ToStatusChangedEvent(approval, eventId, occurredAt));
    }

    public async Task OnReconnectedAsync(CancellationToken cancellationToken)
    {
        var now = Clock.GetUtcNow();
        bool isInitialConnect;
        DateTimeOffset watermark;
        lock (_stateGate)
        {
            isInitialConnect = !_hasConnectedOnce;
            watermark = _lastReconciledUtc;
        }

        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetService<IApprovalRequestRepository>();
        if (repo is null)
            return;

        var querySince = isInitialConnect ? now.AddHours(-24) : watermark;
        var recent = await repo.ListRecentTransitionsAsync(querySince, MaxReconcileBatchSize, cancellationToken);

        if (isInitialConnect)
        {
            foreach (var approval in recent)
                TryMarkSeen(BuildDeterministicEventId(approval));

            lock (_stateGate)
            {
                _hasConnectedOnce = true;
                _lastReconciledUtc = now;
            }

            return;
        }

        // Publish missed transitions oldest-first so SSE subscribers observe consistent ordering.
        for (var i = recent.Count - 1; i >= 0; i--)
        {
            var approval = recent[i];
            var eventId = BuildDeterministicEventId(approval);
            if (!TryMarkSeen(eventId))
                continue;

            var occurredAt = approval.ExecutedAtUtc ?? approval.DecidedAtUtc ?? now;
            broadcaster.Publish(ToStatusChangedEvent(approval, eventId, occurredAt));
        }

        lock (_stateGate)
            _lastReconciledUtc = now;
    }

    private static string BuildDeterministicEventId(ApprovalRequest approval) =>
        $"{approval.Id.Value:N}:{approval.RowVersion}";

    private static ApprovalStatusChangedEvent ToStatusChangedEvent(
        ApprovalRequest approval,
        string eventId,
        DateTimeOffset occurredAtUtc) =>
        new(
            eventId,
            approval.Id.Value,
            approval.WorkflowRunId.Value,
            approval.ToolName,
            approval.TargetResource,
            approval.Status.ToString(),
            approval.RequesterPrincipal.ToString(),
            approval.InvolvedDocumentIds,
            occurredAtUtc);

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

    private bool TryMarkSeen(string eventId)
    {
        lock (_stateGate)
        {
            if (!_seenEventIds.Add(eventId))
                return false;

            _seenOrder.Enqueue(eventId);
            while (_seenOrder.Count > MaxSeenEventIds && _seenOrder.TryDequeue(out var evicted))
                _seenEventIds.Remove(evicted);

            return true;
        }
    }
}
