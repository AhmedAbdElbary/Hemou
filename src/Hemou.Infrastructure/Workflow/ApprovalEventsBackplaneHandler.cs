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
    TimeProvider? timeProvider = null,
    int reconcileBatchSize = 100) : IPostgresBackplaneChannelHandler
{
    private const int MaxSeenEventIds = 2_048;
    private static readonly TimeSpan ReconcileLookbackOverlap = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly int _reconcileBatchSize = Math.Max(1, reconcileBatchSize);
    private readonly object _stateGate = new();
    private readonly HashSet<string> _seenEventIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private readonly DateTimeOffset _hostStartedUtc = (timeProvider ?? TimeProvider.System).GetUtcNow();
    private bool _hasReconciledOnce;
    private DateTimeOffset _cursorUtc = (timeProvider ?? TimeProvider.System).GetUtcNow();
    private Guid _cursorId = Guid.Empty;
    private long _resyncSequence;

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

        var eventId = BuildDeterministicEventId(approval);
        if (!TryMarkSeen(eventId))
            return;

        broadcaster.Publish(ToStatusChangedEvent(approval, eventId, approval.StatusUpdatedAtUtc));
    }

    public async Task OnReconnectedAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset scanCursorUtc;
        Guid scanCursorId;
        lock (_stateGate)
        {
            if (_hasReconciledOnce)
            {
                var overlapped = _cursorUtc - ReconcileLookbackOverlap;
                scanCursorUtc = overlapped < _hostStartedUtc ? _hostStartedUtc : overlapped;
                scanCursorId = Guid.Empty;
            }
            else
            {
                scanCursorUtc = _cursorUtc;
                scanCursorId = _cursorId;
            }
        }

        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetService<IApprovalRequestRepository>();
        if (repo is null)
            return;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var batch = await repo.ListTransitionedSinceAsync(
                scanCursorUtc,
                scanCursorId,
                _reconcileBatchSize,
                cancellationToken);

            foreach (var approval in batch)
            {
                var eventId = BuildDeterministicEventId(approval);
                if (TryMarkSeen(eventId))
                    broadcaster.Publish(ToStatusChangedEvent(approval, eventId, approval.StatusUpdatedAtUtc));

                scanCursorUtc = approval.StatusUpdatedAtUtc;
                scanCursorId = approval.Id.Value;
            }

            var now = _clock.GetUtcNow();
            var boundedUtc = scanCursorUtc <= now ? scanCursorUtc : now;
            var boundedId = scanCursorUtc <= now ? scanCursorId : Guid.Empty;

            lock (_stateGate)
            {
                if (boundedUtc > _cursorUtc || (boundedUtc == _cursorUtc && boundedId.CompareTo(_cursorId) > 0))
                {
                    _cursorUtc = boundedUtc;
                    _cursorId = boundedId;
                }
            }

            if (batch.Count < _reconcileBatchSize)
                break;
        }

        lock (_stateGate)
            _hasReconciledOnce = true;

        var resyncNow = _clock.GetUtcNow();
        var seq = Interlocked.Increment(ref _resyncSequence);
        broadcaster.Publish(new ApprovalStatusChangedEvent(
            $"resync:{seq}:{resyncNow.ToUnixTimeMilliseconds()}",
            Guid.Empty,
            Guid.Empty,
            string.Empty,
            string.Empty,
            "ResyncRequired",
            string.Empty,
            [],
            resyncNow));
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
