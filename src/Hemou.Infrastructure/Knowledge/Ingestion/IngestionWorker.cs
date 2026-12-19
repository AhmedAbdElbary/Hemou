using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class IngestionWorker(
    IServiceScopeFactory scopeFactory,
    IIngestionSourceRegistry sourceRegistry,
    LocalFolderConnector folderConnector,
    IngestionWakeupChannel wakeupChannel,
    IngestionWorkerStatus workerStatus,
    IOptions<IngestionOptions> options,
    ILogger<IngestionWorker> logger) : BackgroundService
{
    private readonly string _workerId = $"{Environment.MachineName}-{Guid.NewGuid():N}"[..32];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = options.Value;
        if (!opts.EnableWorker || opts.Sources.Length == 0)
        {
            workerStatus.SetEnabled(false);
            logger.LogInformation("IngestionWorker is disabled or no sources are configured.");
            return;
        }

        workerStatus.SetEnabled(true);
        var pollInterval = TimeSpan.FromSeconds(opts.WorkerPollIntervalSeconds);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                workerStatus.RecordLoopHeartbeat();
                try
                {
                    var processed = await ProcessOneJobAsync(stoppingToken);
                    if (!processed)
                        await wakeupChannel.WaitAsync(pollInterval, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Unhandled error in IngestionWorker loop.");
                    await wakeupChannel.WaitAsync(pollInterval, stoppingToken);
                }
            }
        }
        finally
        {
            workerStatus.MarkStopped();
        }
    }

    public async Task<bool> ProcessOneJobAsync(CancellationToken cancellationToken)
    {
        var staleTimeout = TimeSpan.FromSeconds(options.Value.StaleJobTimeoutSeconds);
        IngestionJob? claimedJob;

        using (var claimScope = scopeFactory.CreateScope())
        {
            var uow = claimScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var jobRepo = claimScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();

            await uow.BeginAsync(cancellationToken);
            try
            {
                claimedJob = await jobRepo.TryClaimNextAsync(_workerId, staleTimeout, cancellationToken);
                await uow.CommitAsync(cancellationToken);
            }
            catch
            {
                await uow.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        if (claimedJob is null || claimedJob.LeaseToken is not { } leaseToken)
            return false;

        IngestionSourceDescriptor? source = null;
        if (claimedJob.Kind != IngestionJobKind.SingleDocument)
        {
            source = sourceRegistry.Get(claimedJob.Source);
            if (source is null)
            {
                await TryFailJobAsync(claimedJob.Id, leaseToken, $"Configured source '{claimedJob.Source}' was not found.", cancellationToken);
                return true;
            }
        }

        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var renewalInterval = TimeSpan.FromSeconds(options.Value.LeaseRenewalIntervalSeconds);
        var renewalTask = RunLeaseRenewalLoopAsync(claimedJob.Id, leaseToken, renewalInterval, jobCts);

        try
        {
            if (claimedJob.Kind == IngestionJobKind.SingleDocument)
                await ExecuteSingleDocumentAsync(claimedJob.Id, leaseToken, claimedJob.TargetDocumentId, jobCts.Token);
            else if (claimedJob.Kind == IngestionJobKind.FullSync)
                await ExecuteFullSyncAsync(claimedJob.Id, leaseToken, source!, jobCts.Token);
            else
                await ExecuteReprocessAsync(claimedJob.Id, leaseToken, source!, jobCts.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Ingestion job {JobId} lost lease or was cancelled.", claimedJob.Id);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ingestion job {JobId} failed.", claimedJob.Id);
            await TryFailJobAsync(claimedJob.Id, leaseToken, "Ingestion job failed unexpectedly.", CancellationToken.None);
        }
        finally
        {
            await jobCts.CancelAsync();
            try
            {
                await renewalTask;
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown or job completion.
            }
        }

        return true;
    }

    private async Task RunLeaseRenewalLoopAsync(
        Guid jobId,
        Guid leaseToken,
        TimeSpan interval,
        CancellationTokenSource jobCts)
    {
        while (!jobCts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, jobCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                using var scope = scopeFactory.CreateScope();
                var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
                var renewed = await jobRepo.TryRenewLeaseAsync(jobId, leaseToken, DateTimeOffset.UtcNow, jobCts.Token);
                if (!renewed)
                {
                    logger.LogWarning("Lease lost for job {JobId}; cancelling worker execution.", jobId);
                    await jobCts.CancelAsync();
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Lease renewal failed for job {JobId}; cancelling worker execution.", jobId);
                await jobCts.CancelAsync();
                return;
            }
        }
    }

    private async Task ExecuteFullSyncAsync(
        Guid jobId,
        Guid leaseToken,
        IngestionSourceDescriptor source,
        CancellationToken cancellationToken)
    {
        var files = folderConnector.EnumerateFiles(source.RootPath);
        if (!await TryUpdateProgressAsync(jobId, leaseToken, discovered: files.Count, cancellationToken: cancellationToken))
            throw new OperationCanceledException("Lease lost before recording discovered count.");

        var seenExternalIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            seenExternalIds.Add(file.ExternalId);

            var result = await ExecuteInDocumentScopeAsync(
                jobId,
                leaseToken,
                async sp =>
                {
                    var service = sp.GetRequiredService<IngestDocumentService>();
                    return await service.IngestFileAsync(file, source, cancellationToken);
                },
                cancellationToken);

            var updated = result.Outcome switch
            {
                FileIngestionOutcome.Processed => await TryUpdateProgressAsync(
                    jobId, leaseToken, processed: 1, embeddingCalls: result.EmbeddingCalls, cancellationToken: cancellationToken),
                FileIngestionOutcome.Skipped => await TryUpdateProgressAsync(
                    jobId, leaseToken, skipped: 1, cancellationToken: cancellationToken),
                FileIngestionOutcome.Failed => await TryUpdateProgressAsync(
                    jobId, leaseToken, failed: 1, cancellationToken: cancellationToken),
                _ => true
            };

            if (!updated)
                throw new OperationCanceledException("Lease lost during job progress update.");
        }

        IReadOnlyList<Document> existingDocs;
        using (var listScope = scopeFactory.CreateScope())
        {
            var docRepo = listScope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            existingDocs = await docRepo.ListBySourceAsync(source.Name, cancellationToken);
        }

        foreach (var doc in existingDocs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seenExternalIds.Contains(doc.ExternalId))
                continue;

            var deleted = await ExecuteDeleteScopeAsync(jobId, leaseToken, doc.Id, cancellationToken);
            if (deleted)
            {
                if (!await TryUpdateProgressAsync(jobId, leaseToken, deleted: 1, cancellationToken: cancellationToken))
                    throw new OperationCanceledException("Lease lost during deletion progress update.");
            }
        }

        await TryCompleteJobAsync(jobId, leaseToken, cancellationToken);
    }

    private async Task ExecuteReprocessAsync(
        Guid jobId,
        Guid leaseToken,
        IngestionSourceDescriptor source,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Document> docs;
        using (var listScope = scopeFactory.CreateScope())
        {
            var docRepo = listScope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            docs = await docRepo.ListForReprocessAsync(source.Name, onlyOutdated: true, cancellationToken);
        }

        if (!await TryUpdateProgressAsync(jobId, leaseToken, discovered: docs.Count, cancellationToken: cancellationToken))
            throw new OperationCanceledException("Lease lost before recording reprocess discovered count.");

        foreach (var docRef in docs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await ExecuteInDocumentScopeAsync(
                jobId,
                leaseToken,
                async sp =>
                {
                    var repo = sp.GetRequiredService<IDocumentRepository>();
                    var doc = await repo.GetAsync(docRef.Id, cancellationToken);
                    if (doc is null || doc.Status == DocumentStatus.Deleted)
                        return new FileIngestionResult(FileIngestionOutcome.Skipped, 0);

                    var service = sp.GetRequiredService<IngestDocumentService>();
                    return await service.ReprocessFromBlobAsync(doc, source, cancellationToken);
                },
                cancellationToken);

            var updated = result.Outcome switch
            {
                FileIngestionOutcome.Processed => await TryUpdateProgressAsync(
                    jobId, leaseToken, processed: 1, embeddingCalls: result.EmbeddingCalls, cancellationToken: cancellationToken),
                FileIngestionOutcome.Skipped => await TryUpdateProgressAsync(
                    jobId, leaseToken, skipped: 1, cancellationToken: cancellationToken),
                FileIngestionOutcome.Failed => await TryUpdateProgressAsync(
                    jobId, leaseToken, failed: 1, cancellationToken: cancellationToken),
                _ => true
            };

            if (!updated)
                throw new OperationCanceledException("Lease lost during reprocess progress update.");
        }

        await TryCompleteJobAsync(jobId, leaseToken, cancellationToken);
    }

    private async Task ExecuteSingleDocumentAsync(
        Guid jobId,
        Guid leaseToken,
        Guid? targetDocumentId,
        CancellationToken cancellationToken)
    {
        if (!targetDocumentId.HasValue || targetDocumentId.Value == Guid.Empty)
        {
            await TryFailJobAsync(jobId, leaseToken, "Single-document job is missing target document ID.", cancellationToken);
            return;
        }

        if (!await TryUpdateProgressAsync(jobId, leaseToken, discovered: 1, cancellationToken: cancellationToken))
            throw new OperationCanceledException("Lease lost before recording single-document discovered count.");

        var result = await ExecuteInDocumentScopeAsync(
            jobId,
            leaseToken,
            async sp =>
            {
                var repo = sp.GetRequiredService<IDocumentRepository>();
                var doc = await repo.GetAsync(targetDocumentId.Value, cancellationToken);
                if (doc is null || doc.Status == DocumentStatus.Deleted)
                    return new FileIngestionResult(FileIngestionOutcome.Skipped, 0);

                var service = sp.GetRequiredService<IngestDocumentService>();
                return await service.ProcessUploadedDocumentAsync(doc, cancellationToken: cancellationToken);
            },
            cancellationToken);

        var updated = result.Outcome switch
        {
            FileIngestionOutcome.Processed => await TryUpdateProgressAsync(
                jobId, leaseToken, processed: 1, embeddingCalls: result.EmbeddingCalls, cancellationToken: cancellationToken),
            FileIngestionOutcome.Skipped => await TryUpdateProgressAsync(
                jobId, leaseToken, skipped: 1, cancellationToken: cancellationToken),
            FileIngestionOutcome.Failed => await TryUpdateProgressAsync(
                jobId, leaseToken, failed: 1, cancellationToken: cancellationToken),
            _ => true
        };

        if (!updated)
            throw new OperationCanceledException("Lease lost during single-document progress update.");

        await TryCompleteJobAsync(jobId, leaseToken, cancellationToken);
    }

    private async Task<FileIngestionResult> ExecuteInDocumentScopeAsync(
        Guid jobId,
        Guid leaseToken,
        Func<IServiceProvider, Task<FileIngestionResult>> action,
        CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();

        await uow.BeginAsync(cancellationToken);
        FileIngestionResult result;
        try
        {
            result = await action(scope.ServiceProvider);

            // Fence document commit against the active lease inside the same DB transaction.
            if (!await jobRepo.VerifyLeaseInTransactionAsync(jobId, leaseToken, cancellationToken))
            {
                await uow.RollbackAsync(CancellationToken.None);
                throw new OperationCanceledException("Lease lost before committing document changes.");
            }

            await uow.SaveChangesAsync(cancellationToken);
            await uow.CommitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await uow.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Document ingestion failed inside transaction; rolling back.");
            await uow.RollbackAsync(CancellationToken.None);
            return new FileIngestionResult(FileIngestionOutcome.Failed, 0);
        }

        var events = uow.CollectAndClearDomainEvents();
        if (events.Count > 0)
            await dispatcher.DispatchAsync(events, cancellationToken);

        if (result.Outcome == FileIngestionOutcome.Processed &&
            result.DocumentId is { } docId &&
            result.ChunkCount > 0 &&
            !string.IsNullOrEmpty(result.IndexProfile))
        {
            var service = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await service.PublishPostCommitNotificationsAsync(
                docId,
                result.ChunkCount,
                result.IndexProfile,
                removed: false,
                cancellationToken);
        }

        return result;
    }

    private async Task<bool> ExecuteDeleteScopeAsync(
        Guid jobId,
        Guid leaseToken,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();

        await uow.BeginAsync(cancellationToken);
        try
        {
            if (!await jobRepo.VerifyLeaseInTransactionAsync(jobId, leaseToken, cancellationToken))
            {
                await uow.RollbackAsync(CancellationToken.None);
                throw new OperationCanceledException("Lease lost before deleting missing document.");
            }

            var repo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            var doc = await repo.GetAsync(documentId, cancellationToken);
            if (doc is null || doc.Status == DocumentStatus.Deleted)
            {
                await uow.RollbackAsync(CancellationToken.None);
                return false;
            }

            var service = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await service.DeleteMissingDocumentAsync(doc, cancellationToken);
            await uow.SaveChangesAsync(cancellationToken);
            await uow.CommitAsync(cancellationToken);

            var events = uow.CollectAndClearDomainEvents();
            if (events.Count > 0)
                await dispatcher.DispatchAsync(events, cancellationToken);

            await service.PublishPostCommitNotificationsAsync(documentId, 0, string.Empty, removed: true, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            await uow.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to reconcile deleted document {DocumentId}.", documentId);
            await uow.RollbackAsync(CancellationToken.None);
            return false;
        }
    }

    private async Task<bool> TryUpdateProgressAsync(
        Guid jobId,
        Guid leaseToken,
        int discovered = 0,
        int processed = 0,
        int skipped = 0,
        int failed = 0,
        int deleted = 0,
        int embeddingCalls = 0,
        CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
        return await jobRepo.TryUpdateProgressAsync(
            jobId,
            leaseToken,
            discovered,
            processed,
            skipped,
            failed,
            deleted,
            embeddingCalls,
            DateTimeOffset.UtcNow,
            cancellationToken);
    }

    private async Task TryCompleteJobAsync(Guid jobId, Guid leaseToken, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();

        var completed = await jobRepo.TryCompleteAsync(jobId, leaseToken, DateTimeOffset.UtcNow, cancellationToken);
        if (completed)
        {
            var job = await jobRepo.GetAsync(jobId, cancellationToken);
            if (job is not null)
            {
                await dispatcher.DispatchAsync(
                    [new IngestionJobCompleted(job.Id, job.Source, job.Kind, IngestionJobStatus.Completed, DateTimeOffset.UtcNow)],
                    cancellationToken);
            }
        }
    }

    private async Task TryFailJobAsync(Guid jobId, Guid leaseToken, string safeMessage, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
            if (await jobRepo.TryFailAsync(jobId, leaseToken, safeMessage, DateTimeOffset.UtcNow, cancellationToken))
            {
                scope.ServiceProvider.GetService<OpsMetrics>()?.RecordIngestionJobFailed();
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to mark job {JobId} as failed.", jobId);
        }
    }
}
