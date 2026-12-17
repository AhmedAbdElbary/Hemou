using System.Diagnostics.Metrics;
using Dapper;
using Hemou.Application.Common.Behaviors;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Observability;

public sealed class OpsMetrics : BackgroundService
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(15);

    private readonly IDbConnectionFactory _connectionFactory;
    private readonly ILogger<OpsMetrics> _logger;
    private readonly TimeSpan _pollInterval;
    private readonly Meter _meter;
    private readonly Counter<long> _ingestionJobsFailed;

    private long _pendingOutboxMessages;
    private long _pendingIngestionJobs;

    public OpsMetrics(
        IDbConnectionFactory connectionFactory,
        ILogger<OpsMetrics> logger,
        TimeSpan? pollInterval = null,
        IOptions<RuntimeOptions>? runtimeOptions = null)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
        _pollInterval = pollInterval ?? DefaultPollInterval;

        var roleTag = (runtimeOptions?.Value.Role ?? RuntimeRole.All).ToString().ToLowerInvariant();
        _meter = new Meter(
            ObservabilityConstants.MeterName,
            version: null,
            tags: [new KeyValuePair<string, object?>("hemou.runtime.role", roleTag)]);
        _meter.CreateObservableGauge(
            "hemou.outbox.pending_messages",
            () => Interlocked.Read(ref _pendingOutboxMessages),
            description: "Number of unprocessed transactional outbox messages.");
        _meter.CreateObservableGauge(
            "hemou.ingestion.jobs_pending",
            () => Interlocked.Read(ref _pendingIngestionJobs),
            description: "Number of queued or running ingestion jobs.");
        _ingestionJobsFailed = _meter.CreateCounter<long>(
            "hemou.ingestion.jobs_failed",
            description: "Total number of failed ingestion jobs.");
    }

    public void RecordIngestionJobFailed() => _ingestionJobsFailed.Add(1);

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken);
            var counts = await conn.QuerySingleAsync<OpsQueueCounts>(
                new CommandDefinition(
                    """
                    SELECT
                        (SELECT COUNT(*) FROM hemou_meta.outbox_messages WHERE processed_at IS NULL) AS PendingOutbox,
                        (SELECT COUNT(*) FROM knowledge.ingestion_jobs WHERE status IN ('Queued', 'Running')) AS PendingJobs;
                    """,
                    cancellationToken: cancellationToken));

            Interlocked.Exchange(ref _pendingOutboxMessages, counts.PendingOutbox);
            Interlocked.Exchange(ref _pendingIngestionJobs, counts.PendingJobs);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to refresh operational queue metrics.");
        }
    }

    public override void Dispose()
    {
        _meter.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_pollInterval);
        await RefreshAsync(stoppingToken);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RefreshAsync(stoppingToken);
        }
    }
}
