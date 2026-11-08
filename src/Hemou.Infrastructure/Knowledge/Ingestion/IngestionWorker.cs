using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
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

        if (claimedJob is null)
            return false;

        var source = sourceRegistry.Get(claimedJob.Source);
        if (source is null)
        {
            await FailJobAsync(claimedJob.Id, $"Configured source '{claimedJob.Source}' was not found.", cancellationToken);
            return true;
        }

        try
        {
            if (claimedJob.Kind == IngestionJobKind.FullSync)
                await ExecuteFullSyncAsync(claimedJob.Id, source, cancellationToken);
            else
                await ExecuteReprocessAsync(claimedJob.Id, source, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ingestion job {JobId} failed.", claimedJob.Id);
            await FailJobAsync(claimedJob.Id, "Ingestion job failed unexpectedly.", CancellationToken.None);
        }

        return true;
    }

    private async Task ExecuteFullSyncAsync(
        Guid jobId,
        IngestionSourceDescriptor source,
        CancellationToken cancellationToken)
    {
        var files = folderConnector.EnumerateFiles(source.RootPath);
        await UpdateJobAsync(jobId, job => job.RecordDiscovered(files.Count), cancellationToken);

        var seenExternalIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            seenExternalIds.Add(file.ExternalId);
            var (outcome, embedCalls) = await ExecuteInDocumentScopeAsync(
                async sp =>
                {
                    var service = sp.GetRequiredService<IngestDocumentService>();
                    return await service.IngestFileAsync(file, source, cancellationToken);
                },
                cancellationToken);

            await UpdateJobAsync(jobId, job =>
            {
                job.Heartbeat(_workerId);
                switch (outcome)
                {
                    case FileIngestionOutcome.Processed:
                        job.RecordProcessed();
                        if (embedCalls > 0)
                            job.RecordEmbeddingCalls(embedCalls);
                        break;
                    case FileIngestionOutcome.Skipped:
                        job.RecordSkipped();
                        break;
                    case FileIngestionOutcome.Failed:
                        job.RecordFailed();
                        break;
                }
            }, cancellationToken);
        }

        IReadOnlyList<Document> existingDocs;
        using (var listScope = scopeFactory.CreateScope())
        {
            var docRepo = listScope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            existingDocs = await docRepo.ListBySourceAsync(source.Name, cancellationToken);
        }

        foreach (var doc in existingDocs)
        {
            if (seenExternalIds.Contains(doc.ExternalId))
                continue;

            var deleted = await ExecuteDeleteScopeAsync(doc.Id, cancellationToken);
            if (deleted)
            {
                await UpdateJobAsync(jobId, job =>
                {
                    job.Heartbeat(_workerId);
                    job.RecordDeleted();
                }, cancellationToken);
            }
        }

        await CompleteJobAsync(jobId, cancellationToken);
    }

    private async Task ExecuteReprocessAsync(
        Guid jobId,
        IngestionSourceDescriptor source,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Document> docs;
        using (var listScope = scopeFactory.CreateScope())
        {
            var docRepo = listScope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            docs = await docRepo.ListForReprocessAsync(source.Name, onlyOutdated: true, cancellationToken);
        }

        await UpdateJobAsync(jobId, job => job.RecordDiscovered(docs.Count), cancellationToken);

        foreach (var docRef in docs)
        {
            var (outcome, embedCalls) = await ExecuteInDocumentScopeAsync(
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

            await UpdateJobAsync(jobId, job =>
            {
                job.Heartbeat(_workerId);
                switch (outcome)
                {
                    case FileIngestionOutcome.Processed:
                        job.RecordProcessed();
                        if (embedCalls > 0)
                            job.RecordEmbeddingCalls(embedCalls);
                        break;
                    case FileIngestionOutcome.Skipped:
                        job.RecordSkipped();
                        break;
                    case FileIngestionOutcome.Failed:
                        job.RecordFailed();
                        break;
                }
            }, cancellationToken);
        }

        await CompleteJobAsync(jobId, cancellationToken);
    }

    private async Task<FileIngestionResult> ExecuteInDocumentScopeAsync(
        Func<IServiceProvider, Task<FileIngestionResult>> action,
        CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();

        await uow.BeginAsync(cancellationToken);
        try
        {
            var result = await action(scope.ServiceProvider);
            await uow.SaveChangesAsync(cancellationToken);
            await uow.CommitAsync(cancellationToken);

            var events = uow.CollectAndClearDomainEvents();
            if (events.Count > 0)
                await dispatcher.DispatchAsync(events, cancellationToken);

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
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
    }

    private async Task<bool> ExecuteDeleteScopeAsync(Guid documentId, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();

        await uow.BeginAsync(cancellationToken);
        try
        {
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
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to reconcile deleted document {DocumentId}.", documentId);
            await uow.RollbackAsync(CancellationToken.None);
            return false;
        }
    }

    private async Task UpdateJobAsync(Guid jobId, Action<IngestionJob> update, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();

        await uow.BeginAsync(cancellationToken);
        try
        {
            var job = await jobRepo.GetAsync(jobId, cancellationToken);
            if (job is null)
            {
                await uow.RollbackAsync(CancellationToken.None);
                return;
            }

            update(job);
            await uow.SaveChangesAsync(cancellationToken);
            await uow.CommitAsync(cancellationToken);
        }
        catch
        {
            await uow.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task CompleteJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();

        await uow.BeginAsync(cancellationToken);
        try
        {
            var job = await jobRepo.GetAsync(jobId, cancellationToken);
            if (job is not null && job.Status == IngestionJobStatus.Running)
            {
                job.Complete();
                await uow.SaveChangesAsync(cancellationToken);
            }

            await uow.CommitAsync(cancellationToken);

            var events = uow.CollectAndClearDomainEvents();
            if (events.Count > 0)
                await dispatcher.DispatchAsync(events, cancellationToken);
        }
        catch
        {
            await uow.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task FailJobAsync(Guid jobId, string safeMessage, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IIngestionJobRepository>();

        await uow.BeginAsync(cancellationToken);
        try
        {
            var job = await jobRepo.GetAsync(jobId, cancellationToken);
            if (job is not null && job.Status == IngestionJobStatus.Running)
            {
                job.Fail(safeMessage);
                await uow.SaveChangesAsync(cancellationToken);
            }

            await uow.CommitAsync(cancellationToken);
        }
        catch
        {
            await uow.RollbackAsync(CancellationToken.None);
        }
    }
}
