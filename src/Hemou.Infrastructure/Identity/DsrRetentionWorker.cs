using Dapper;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Identity;

/// <summary>
/// Purges finished data subject request records older than <see cref="PrivacyOptions.DsrRecordRetentionDays"/>.
/// Export files are generated on download and never stored, so only the request rows need purging;
/// audit entries and DSR tombstones stay in the hash chain.
/// </summary>
public sealed class DsrRetentionWorker(
    IDbConnectionFactory connectionFactory,
    IOptions<PrivacyOptions> options,
    ILogger<DsrRetentionWorker> logger,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromHours(1);

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<int> PurgeExpiredRequestsAsync(
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default)
    {
        var cutoff = (asOfUtc ?? Clock.GetUtcNow()).ToUniversalTime()
            .AddDays(-options.Value.DsrRecordRetentionDays);

        const string deleteSql = """
            DELETE FROM identity.data_subject_requests
            WHERE status IN ('Completed', 'Failed')
              AND COALESCE(completed_at_utc, requested_at_utc) < @CutoffUtc;
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var purged = await conn.ExecuteAsync(new CommandDefinition(
            deleteSql,
            new { CutoffUtc = cutoff },
            cancellationToken: cancellationToken));

        if (purged > 0)
            logger.LogInformation("Purged {Count} data subject request records finished before {CutoffUtc}.", purged, cutoff);

        return purged;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PurgeExpiredRequestsAsync(cancellationToken: stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error in DsrRetentionWorker loop.");
            }

            try
            {
                await Task.Delay(PollInterval, Clock, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
