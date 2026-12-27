using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using Hemou.Application;
using Hemou.Application.Admin;
using Hemou.Application.Common;
using Hemou.Application.Common.Behaviors;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.SharedKernel;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Classification;
using Hemou.Infrastructure.Knowledge.Extraction;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Revisions;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Observability;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Mediator;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class IngestionPipelineIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-ing-{Guid.NewGuid():N}");
    private readonly List<string> _createdSources = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_createdSources.Count > 0)
        {
            await using var conn = new Npgsql.NpgsqlConnection(postgres.ConnectionString);
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                "DELETE FROM knowledge.ingestion_jobs WHERE source = ANY(@sources);",
                new { sources = _createdSources.ToArray() });
        }

        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task IngestionWorker_WhenJobFails_IncrementsOpsMetricsFailedCounter()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("ops-metrics-fail");
        await using var provider = BuildProvider(sourceName, sourceDir);

        _ = provider.GetRequiredService<OpsMetrics>();
        long failedCount = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == ObservabilityConstants.MeterName &&
                instrument.Name == "hemou.ingestion.jobs_failed")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) =>
        {
            Interlocked.Add(ref failedCount, measurement);
        });
        listener.Start();

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        var jobId = Guid.NewGuid();
        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO knowledge.ingestion_jobs (id, source, kind, status, requested_at, version)
                VALUES (@id, @source, 'SingleDocument', 'Queued', now(), 1);
                """,
                new { id = jobId, source = sourceName });
        }

        var worker = provider.GetRequiredService<IngestionWorker>();
        Assert.True(await worker.ProcessOneJobAsync(CancellationToken.None));

        Assert.Equal(1L, Interlocked.Read(ref failedCount));
    }

    [Fact]
    public async Task SkipLocked_TwoConcurrentClaimers_NeverClaimSameJob()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("skip-locked");
        await using var provider = BuildProvider(sourceName, sourceDir);

        using (var scope = provider.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var res = await mediator.Send(new StartIngestionJobCommand(sourceName));
            Assert.True(res.IsSuccess);
        }

        var stale = TimeSpan.FromMinutes(5);
        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();

        var uow1 = scope1.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var uow2 = scope2.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repo1 = scope1.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
        var repo2 = scope2.ServiceProvider.GetRequiredService<IIngestionJobRepository>();

        await uow1.BeginAsync();
        await uow2.BeginAsync();

        var claim1 = await repo1.TryClaimNextAsync("w1", stale);
        var claim2 = await repo2.TryClaimNextAsync("w2", stale);

        await uow1.CommitAsync();
        await uow2.CommitAsync();

        var claimed = new[] { claim1, claim2 }.Where(c => c is not null).ToList();
        Assert.Single(claimed);
    }

    [Fact]
    public async Task StartIngestionJobCommand_DuplicateActiveJob_ReturnsConflict()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("dup-job");
        await using var provider = BuildProvider(sourceName, sourceDir);

        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        var first = await mediator.Send(new StartIngestionJobCommand(sourceName));
        var second = await mediator.Send(new StartIngestionJobCommand(sourceName));

        Assert.True(first.IsSuccess);
        Assert.True(second.IsFailure);
        Assert.Equal("ingestion.conflict", second.Error.Code);
    }

    [Fact]
    public async Task CrashRecovery_StaleRunningJob_IsReclaimedAndCompleted()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("crash-rec");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "guide.md"), "# Guide\nRecovered content.");
        await using var provider = BuildProvider(sourceName, sourceDir, staleSeconds: 10, leaseRenewalSeconds: 2);

        Guid jobId;
        using (var scope = provider.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            jobId = (await mediator.Send(new StartIngestionJobCommand(sourceName))).Value;
        }

        // Simulate a crashed worker that claimed the job and left a stale heartbeat
        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                UPDATE knowledge.ingestion_jobs
                SET status = 'Running',
                    claimed_by = 'dead-worker',
                    started_at = now() - interval '10 minutes',
                    heartbeat_at = now() - interval '10 minutes'
                WHERE id = @jobId;
                """,
                new { jobId });
        }

        var worker = provider.GetRequiredService<IngestionWorker>();
        var ran = await worker.ProcessOneJobAsync(CancellationToken.None);
        Assert.True(ran);

        using var checkScope = provider.CreateScope();
        var job = await checkScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>().GetAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(IngestionJobStatus.Completed, job.Status);
        Assert.Equal(1, job.Processed);
    }

    [Fact]
    public async Task DecisionX1_FailureInProjectionWriter_RollsBackDocumentAndChunks()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("x1-rollback");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "spec.md"), "# Spec\nAtomic write test.");

        await using var provider = BuildProvider(sourceName, sourceDir, throwOnProjectionWrite: true);

        Guid jobId;
        using (var scope = provider.CreateScope())
        {
            jobId = (await scope.ServiceProvider.GetRequiredService<IMediator>()
                .Send(new StartIngestionJobCommand(sourceName))).Value;
        }

        var worker = provider.GetRequiredService<IngestionWorker>();
        await worker.ProcessOneJobAsync(CancellationToken.None);

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connFactory.OpenConnectionAsync();

        var docCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM knowledge.documents WHERE source = @sourceName", new { sourceName });
        var chunkCountForDoc = await conn.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(*) FROM retrieval.chunks c
            WHERE EXISTS (SELECT 1 FROM knowledge.documents d WHERE d.id = c.document_id AND d.source = @sourceName)
               OR c.content LIKE '%Atomic write test.%'
            """,
            new { sourceName });

        Assert.Equal(0, docCount);
        Assert.Equal(0, chunkCountForDoc);

        using var checkScope = provider.CreateScope();
        var job = await checkScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>().GetAsync(jobId);
        Assert.Equal(IngestionJobStatus.Completed, job!.Status);
        Assert.Equal(1, job.Failed);
    }

    [Fact]
    public async Task IncrementalSync_UnchangedRerun_ZeroEmbeddingCalls_AndAclOnlyUpdate_ZeroEmbeddingCalls()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("incremental");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "doc.md"), "# Title\nHello world.");

        var generator = new CountingEmbeddingGenerator(dims: 4);
        await using (var provider = BuildProvider(sourceName, sourceDir, principals: ["group:eng"], generator: generator))
        {
            await RunFullSyncAsync(provider, sourceName);
            var firstCalls = generator.CallCount;
            Assert.True(firstCalls > 0);

            // Rerun unchanged -> 0 new embedding calls
            generator.ResetCount();
            var secondJob = await RunFullSyncAsync(provider, sourceName);
            Assert.Equal(0, generator.CallCount);
            Assert.Equal(1, secondJob.Skipped);
        }

        // ACL-only change -> doc + chunk ACL updated, 0 embedding calls
        generator.ResetCount();
        await using (var provider2 = BuildProvider(sourceName, sourceDir, principals: ["group:qa", "role:admin"], generator: generator))
        {
            var aclJob = await RunFullSyncAsync(provider2, sourceName);
            Assert.Equal(0, generator.CallCount);
            Assert.Equal(1, aclJob.Processed);

            var connFactory = provider2.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            var docRow = await conn.QuerySingleAsync<(Guid Id, string[] Principals, string DocType)>(
                "SELECT id, allowed_principals, document_type FROM knowledge.documents WHERE source = @sourceName",
                new { sourceName });

            Assert.Equal(["group:qa", "role:admin"], docRow.Principals);
            Assert.Equal("Generic", docRow.DocType);

            var chunkRow = await conn.QuerySingleAsync<(string[] Principals, string DocType)>(
                "SELECT allowed_principals, document_type FROM retrieval.chunks WHERE document_id = @docId",
                new { docId = docRow.Id });

            Assert.Equal(["group:qa", "role:admin"], chunkRow.Principals);
            Assert.Equal("Generic", chunkRow.DocType);
        }
    }

    [Fact]
    public async Task ModifiedAndDeletedFiles_UnsupportedAndCorruptPdf_HandledCorrectly()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("mod-del");
        var mdPath = Path.Combine(sourceDir, "notes.md");
        await File.WriteAllTextAsync(mdPath, "# Notes\nOriginal content alpha.");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "tool.exe"), "MZ-not-an-exe");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "bad.pdf"), "%PDF-1.7\ncorrupt-payload");

        await using var provider = BuildProvider(sourceName, sourceDir);
        var firstJob = await RunFullSyncAsync(provider, sourceName);

        Assert.Equal(IngestionJobStatus.Completed, firstJob.Status);
        Assert.Equal(3, firstJob.Discovered);
        Assert.Equal(2, firstJob.Processed); // notes.md (Indexed) + tool.exe (Unsupported)
        Assert.Equal(1, firstJob.Failed);    // bad.pdf (Failed)

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            var exeStatus = await conn.QuerySingleAsync<(string Level, string Status, Guid Id)>(
                "SELECT level, status, id FROM knowledge.documents WHERE source = @sourceName AND external_id = 'tool.exe'",
                new { sourceName });
            Assert.Equal("L0Stored", exeStatus.Level);
            Assert.Equal("Unsupported", exeStatus.Status);

            var exeChunks = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = @id", new { id = exeStatus.Id });
            Assert.Equal(0, exeChunks);

            var pdfStatus = await conn.QuerySingleAsync<string>(
                "SELECT status FROM knowledge.documents WHERE source = @sourceName AND external_id = 'bad.pdf'",
                new { sourceName });
            Assert.Equal("Failed", pdfStatus);
        }

        // Modify notes.md and delete bad.pdf
        await File.WriteAllTextAsync(mdPath, "# Notes\nUpdated content omega.");
        File.Delete(Path.Combine(sourceDir, "bad.pdf"));

        var secondJob = await RunFullSyncAsync(provider, sourceName);
        Assert.Equal(1, secondJob.Deleted);

        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            var notesId = await conn.QuerySingleAsync<Guid>(
                "SELECT id FROM knowledge.documents WHERE source = @sourceName AND external_id = 'notes.md'",
                new { sourceName });
            var contents = (await conn.QueryAsync<string>(
                "SELECT content FROM retrieval.chunks WHERE document_id = @id", new { id = notesId })).ToList();
            Assert.Single(contents);
            Assert.Contains("Updated content omega", contents[0]);
            Assert.DoesNotContain("Original content alpha", contents[0]);

            var deletedPdfCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM knowledge.documents WHERE source = @sourceName AND external_id = 'bad.pdf'",
                new { sourceName });
            Assert.Equal(0, deletedPdfCount);
        }
    }

    [Fact]
    public async Task ReprocessFromBlobStore_WithSourceFileDeletedFromDisk_SucceedsAfterFormatEnabled()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("reprocess-blob");
        var txtPath = Path.Combine(sourceDir, "manual.txt");
        await File.WriteAllTextAsync(txtPath, "Pump manual paragraph from blob store.");

        // First ingest with PlainText format disabled -> stored at L0 Unsupported
        await using (var providerDisabled = BuildProvider(sourceName, sourceDir, textFormatEnabled: false))
        {
            await RunFullSyncAsync(providerDisabled, sourceName);
        }

        // Delete the source file from disk to prove reprocess reads from blob store, not source
        File.Delete(txtPath);

        await using (var providerEnabled = BuildProvider(sourceName, sourceDir, textFormatEnabled: true))
        {
            using (var scope = providerEnabled.CreateScope())
            {
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var res = await mediator.Send(new ReprocessDocumentsCommand(sourceName, OnlyOutdated: true));
                Assert.True(res.IsSuccess);
                Assert.Single(res.Value);
            }

            var worker = providerEnabled.GetRequiredService<IngestionWorker>();
            Assert.True(await worker.ProcessOneJobAsync(CancellationToken.None));

            var connFactory = providerEnabled.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            var docRow = await conn.QuerySingleAsync<(Guid Id, string Status, string Level)>(
                "SELECT id, status, level FROM knowledge.documents WHERE source = @sourceName AND external_id = 'manual.txt'",
                new { sourceName });

            Assert.Equal("Indexed", docRow.Status);
            Assert.Equal("L2Indexed", docRow.Level);

            var chunkText = await conn.QuerySingleAsync<string>(
                "SELECT content FROM retrieval.chunks WHERE document_id = @id",
                new { id = docRow.Id });
            Assert.Contains("Pump manual paragraph", chunkText);
        }
    }

    [Fact]
    public async Task ModifiedFile_WhenEmbeddingFails_DropsStaleChunksAndMarksFailed()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("stale-chunks");
        var mdPath = Path.Combine(sourceDir, "spec.md");
        await File.WriteAllTextAsync(mdPath, "# Spec\nInitial indexed content.");

        var generator = new CountingEmbeddingGenerator(dims: 4);
        await using var provider = BuildProvider(sourceName, sourceDir, generator: generator);

        var firstJob = await RunFullSyncAsync(provider, sourceName);
        Assert.Equal(IngestionJobStatus.Completed, firstJob.Status);

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        Guid docId;
        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            docId = await conn.QuerySingleAsync<Guid>(
                "SELECT id FROM knowledge.documents WHERE source = @sourceName AND external_id = 'spec.md'",
                new { sourceName });
            var initialChunks = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = @docId", new { docId });
            Assert.True(initialChunks > 0);
        }

        // Modify file and force embedding failure
        await File.WriteAllTextAsync(mdPath, "# Spec\nModified content that fails embedding.");
        generator.ShouldThrow = true;

        var secondJob = await RunFullSyncAsync(provider, sourceName);
        Assert.Equal(1, secondJob.Failed);

        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            var status = await conn.QuerySingleAsync<string>(
                "SELECT status FROM knowledge.documents WHERE id = @docId", new { docId });
            var remainingChunks = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = @docId", new { docId });

            Assert.Equal("Failed", status);
            Assert.Equal(0, remainingChunks);
        }
    }

    [Fact]
    public async Task ReprocessOnlyOutdated_TwoIndexedDocsOneFlagged_ProcessesOnlyFlaggedDoc()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("reprocess-flagged");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "doc-a.md"), "# Doc A\nAlpha content.");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "doc-b.md"), "# Doc B\nBeta content.");

        var generator = new CountingEmbeddingGenerator(dims: 4);
        await using var provider = BuildProvider(sourceName, sourceDir, generator: generator);

        await RunFullSyncAsync(provider, sourceName);
        Assert.Equal(2, generator.CallCount);

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "UPDATE knowledge.documents SET is_outdated = true WHERE source = @sourceName AND external_id = 'doc-a.md';",
                new { sourceName });
        }

        generator.ResetCount();
        Guid reprocessJobId;
        using (var scope = provider.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var res = await mediator.Send(new ReprocessDocumentsCommand(sourceName, OnlyOutdated: true));
            Assert.True(res.IsSuccess);
            reprocessJobId = Assert.Single(res.Value);
        }

        var worker = provider.GetRequiredService<IngestionWorker>();
        Assert.True(await worker.ProcessOneJobAsync(CancellationToken.None));

        using var checkScope = provider.CreateScope();
        var job = await checkScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>().GetAsync(reprocessJobId);
        Assert.NotNull(job);
        Assert.Equal(IngestionJobStatus.Completed, job.Status);
        Assert.Equal(1, job.Discovered);
        Assert.Equal(1, job.Processed);
        // Unchanged text is served by the M7 bounded embedding cache, so no provider call is made or counted.
        Assert.Equal(0, job.EmbeddingCalls);
        Assert.Equal(0, generator.CallCount);
    }

    [Fact]
    public async Task LeaseFencing_WhenStaleJobReclaimedByWorkerB_WorkerACancelsAndCannotMutateJob()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("lease-fence");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "doc.md"), "# Lease\nFencing test.");

        var workerAEnteredEmbed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workerACancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var slowGenerator = new BlockingEmbeddingGenerator(dims: 4, workerAEnteredEmbed, workerACancelled);

        await using var providerA = BuildProvider(
            sourceName,
            sourceDir,
            generator: null,
            customGenerator: slowGenerator,
            staleSeconds: 5,
            leaseRenewalSeconds: 1);

        await using var providerB = BuildProvider(
            sourceName,
            sourceDir,
            staleSeconds: 5,
            leaseRenewalSeconds: 1);

        Guid jobId;
        using (var scope = providerA.CreateScope())
        {
            jobId = (await scope.ServiceProvider.GetRequiredService<IMediator>()
                .Send(new StartIngestionJobCommand(sourceName))).Value;
        }

        var workerA = providerA.GetRequiredService<IngestionWorker>();
        var workerATask = workerA.ProcessOneJobAsync(CancellationToken.None);

        await workerAEnteredEmbed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Capture Worker A's lease token and force heartbeat stale so Worker B can reclaim
        Guid tokenA;
        var connFactory = providerA.GetRequiredService<IDbConnectionFactory>();
        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            tokenA = await conn.QuerySingleAsync<Guid>(
                "SELECT lease_token FROM knowledge.ingestion_jobs WHERE id = @jobId", new { jobId });
            await conn.ExecuteAsync(
                "UPDATE knowledge.ingestion_jobs SET heartbeat_at = now() - interval '10 minutes' WHERE id = @jobId;",
                new { jobId });
        }

        // Worker B reclaims and completes the job with a new lease token
        var workerB = providerB.GetRequiredService<IngestionWorker>();
        Assert.True(await workerB.ProcessOneJobAsync(CancellationToken.None));

        // Worker A's renewal loop detects lease loss and cancels Worker A
        await workerACancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await workerATask.WaitAsync(TimeSpan.FromSeconds(10));

        // Worker A's stale token cannot mutate counters, fail, or complete the job
        using (var scopeA = providerA.CreateScope())
        {
            var repoA = scopeA.ServiceProvider.GetRequiredService<IIngestionJobRepository>();
            Assert.False(await repoA.TryUpdateProgressAsync(jobId, tokenA, 1, 1, 0, 0, 0, 1, DateTimeOffset.UtcNow));
            Assert.False(await repoA.TryFailAsync(jobId, tokenA, "stale fail", DateTimeOffset.UtcNow));
            Assert.False(await repoA.TryCompleteAsync(jobId, tokenA, DateTimeOffset.UtcNow));
        }

        using var checkScope = providerB.CreateScope();
        var finalJob = await checkScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>().GetAsync(jobId);
        Assert.NotNull(finalJob);
        Assert.Equal(IngestionJobStatus.Completed, finalJob.Status);
        Assert.NotEqual(tokenA, finalJob.LeaseToken);
        Assert.Equal(1, finalJob.Discovered);
        Assert.Equal(1, finalJob.Processed);
    }

    [Fact]
    public async Task CrashAfterPartialProgress_SyncAndReprocess_ResetCountersPerAttempt()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("partial-crash");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "a.md"), "# A\nAlpha.");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "b.md"), "# B\nBeta.");

        await using var provider = BuildProvider(sourceName, sourceDir, staleSeconds: 10, leaseRenewalSeconds: 2);
        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();

        // 1. FullSync crash after partial progress (a.md already indexed, counters dirty, stale heartbeat)
        Guid syncJobId;
        using (var scope = provider.CreateScope())
        {
            syncJobId = (await scope.ServiceProvider.GetRequiredService<IMediator>()
                .Send(new StartIngestionJobCommand(sourceName))).Value;
        }

        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                UPDATE knowledge.ingestion_jobs
                SET status = 'Running',
                    claimed_by = 'dead-worker',
                    lease_token = @tok,
                    discovered = 2,
                    processed = 1,
                    started_at = now() - interval '10 minutes',
                    heartbeat_at = now() - interval '10 minutes'
                WHERE id = @syncJobId;
                """,
                new { syncJobId, tok = Guid.NewGuid() });
        }

        var worker = provider.GetRequiredService<IngestionWorker>();
        Assert.True(await worker.ProcessOneJobAsync(CancellationToken.None));

        using (var checkScope = provider.CreateScope())
        {
            var syncJob = await checkScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>().GetAsync(syncJobId);
            Assert.NotNull(syncJob);
            Assert.Equal(IngestionJobStatus.Completed, syncJob.Status);
            Assert.Equal(2, syncJob.Discovered);
            Assert.Equal(2, syncJob.Processed + syncJob.Skipped + syncJob.Failed);
        }

        // 2. Reprocess crash after partial progress
        Guid reprocessJobId;
        using (var scope = provider.CreateScope())
        {
            reprocessJobId = (await scope.ServiceProvider.GetRequiredService<IMediator>()
                .Send(new ReprocessDocumentsCommand(sourceName, OnlyOutdated: false))).Value.Single();
        }

        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                UPDATE knowledge.ingestion_jobs
                SET status = 'Running',
                    claimed_by = 'dead-worker',
                    lease_token = @tok,
                    discovered = 2,
                    processed = 1,
                    started_at = now() - interval '10 minutes',
                    heartbeat_at = now() - interval '10 minutes'
                WHERE id = @reprocessJobId;
                """,
                new { reprocessJobId, tok = Guid.NewGuid() });
        }

        Assert.True(await worker.ProcessOneJobAsync(CancellationToken.None));

        using (var checkScope = provider.CreateScope())
        {
            var reprocessJob = await checkScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>().GetAsync(reprocessJobId);
            Assert.NotNull(reprocessJob);
            Assert.Equal(IngestionJobStatus.Completed, reprocessJob.Status);
            Assert.Equal(2, reprocessJob.Discovered);
            Assert.Equal(2, reprocessJob.Processed + reprocessJob.Skipped + reprocessJob.Failed);
        }
    }

    [Fact]
    public async Task DocumentIndexingCompleted_EmittedOnCommit_NotOnSkipOrRollback()
    {
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("doc-indexed-evt");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "doc.md"), "# Doc\nEvent test content.");

        var recorder = new IndexingEventRecorder();
        await using (var provider = BuildProvider(sourceName, sourceDir, eventRecorder: recorder))
        {
            await RunFullSyncAsync(provider, sourceName);
            var evt = Assert.Single(recorder.Events);
            Assert.True(evt.ChunkCount > 0);
            Assert.Equal("docs", evt.IndexProfile);

            // Unchanged rerun -> Skipped -> no event emitted
            recorder.Events.Clear();
            await RunFullSyncAsync(provider, sourceName);
            Assert.Empty(recorder.Events);
        }

        // Rollback -> no event emitted
        var sourceNameFail = $"src-{Guid.NewGuid():N}";
        var sourceDirFail = CreateTempSubdir("doc-indexed-evt-fail");
        await File.WriteAllTextAsync(Path.Combine(sourceDirFail, "doc.md"), "# Doc\nFail content.");
        var failRecorder = new IndexingEventRecorder();
        await using (var failProvider = BuildProvider(
            sourceNameFail,
            sourceDirFail,
            throwOnProjectionWrite: true,
            eventRecorder: failRecorder))
        {
            await RunFullSyncAsync(failProvider, sourceNameFail);
            Assert.Empty(failRecorder.Events);
        }
    }

    [Fact]
    public void IngestionOptions_LeaseRenewalGreaterOrEqualStaleTimeout_FailsValidation()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Ingestion:StaleJobTimeoutSeconds"] = "30",
                ["Hemou:Ingestion:LeaseRenewalIntervalSeconds"] = "30"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHemouKnowledgeIngestion(config);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<IngestionOptions>>().Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReprocessFromBlobAsync_SetsIngestionAiContext_AndEnforcesSourceEgressPolicy(bool allowEgress)
    {
        var sourceName = $"reproc-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("reproc-ctx");
        var externalCalls = 0;
        var localGenerator = new CountingEmbeddingGenerator(dims: 4);

        var snapshot = CreateExternalRoutingSnapshot(sourceName, allowEgress);
        await using var provider = BuildProvider(
            sourceName,
            sourceDir,
            generator: localGenerator,
            configureServices: services =>
            {
                services.AddScoped<ScopedIntegrationEventOutbox>();
                services.RemoveAll<IAdminConfigurationSnapshotProvider>();
                services.AddSingleton<IAdminConfigurationSnapshotProvider>(new FixedRoutingSnapshotProvider(snapshot));
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new FakeOpenAiEmbeddingHttpClientFactory(() => Interlocked.Increment(ref externalCalls)));
            });

        using var scope = provider.CreateScope();
        var blobStore = scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
        var ingestService = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        await using var content = new MemoryStream(Encoding.UTF8.GetBytes("# Reprocess Doc\nExternal routing check."));
        var blob = await blobStore.PutAsync(content, CancellationToken.None);
        var doc = Document.StoreAtL0(
            Guid.NewGuid(),
            sourceName,
            "reproc-ext-1",
            "Reprocess Doc",
            "reproc.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            blob.Size,
            blob.Hash,
            ContentHash.Parse(blob.Hash.Value),
            AccessControlList.Create([Principal.Parse("group:engineering")]),
            []);

        await unitOfWork.BeginAsync(CancellationToken.None);
        docRepo.Add(doc);
        await unitOfWork.CommitAsync(CancellationToken.None);

        var descriptor = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, sourceDir, "docs", ["group:engineering"]);
        await unitOfWork.BeginAsync(CancellationToken.None);
        var result = await ingestService.ReprocessFromBlobAsync(doc, descriptor, CancellationToken.None);
        await unitOfWork.CommitAsync(CancellationToken.None);

        Assert.Equal(FileIngestionOutcome.Processed, result.Outcome);
        if (allowEgress)
        {
            Assert.True(externalCalls > 0, "Expected bound external embedding provider to be called when source is opted in.");
            Assert.Equal(0, localGenerator.CallCount);
        }
        else
        {
            Assert.Equal(0, externalCalls);
            Assert.True(localGenerator.CallCount > 0, "Expected local fallback embedding generator when source egress is denied.");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProcessUploadedDocumentAsync_SetsIngestionAiContext_AndEnforcesSourceEgressPolicy(bool allowEgress)
    {
        var sourceName = $"upload-{Guid.NewGuid():N}";
        var sourceDir = CreateTempSubdir("upload-ctx");
        var externalCalls = 0;
        var localGenerator = new CountingEmbeddingGenerator(dims: 4);

        var snapshot = CreateExternalRoutingSnapshot(sourceName, allowEgress);
        await using var provider = BuildProvider(
            sourceName,
            sourceDir,
            generator: localGenerator,
            configureServices: services =>
            {
                services.AddScoped<ScopedIntegrationEventOutbox>();
                services.RemoveAll<IAdminConfigurationSnapshotProvider>();
                services.AddSingleton<IAdminConfigurationSnapshotProvider>(new FixedRoutingSnapshotProvider(snapshot));
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new FakeOpenAiEmbeddingHttpClientFactory(() => Interlocked.Increment(ref externalCalls)));
            });

        using var scope = provider.CreateScope();
        var blobStore = scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
        var ingestService = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        await using var content = new MemoryStream(Encoding.UTF8.GetBytes("# Uploaded Doc\nExternal routing check."));
        var blob = await blobStore.PutAsync(content, CancellationToken.None);
        var doc = Document.StoreAtL0(
            Guid.NewGuid(),
            sourceName,
            $"upload:{Guid.NewGuid():N}",
            "Uploaded Doc",
            "uploaded.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            blob.Size,
            blob.Hash,
            ContentHash.Parse(blob.Hash.Value),
            AccessControlList.Create([Principal.Parse("group:engineering")]),
            []);

        await unitOfWork.BeginAsync(CancellationToken.None);
        docRepo.Add(doc);
        await unitOfWork.CommitAsync(CancellationToken.None);

        await unitOfWork.BeginAsync(CancellationToken.None);
        var result = await ingestService.ProcessUploadedDocumentAsync(doc, "docs", CancellationToken.None);
        await unitOfWork.CommitAsync(CancellationToken.None);

        Assert.Equal(FileIngestionOutcome.Processed, result.Outcome);
        if (allowEgress)
        {
            Assert.True(externalCalls > 0, "Expected bound external embedding provider to be called for uploaded document.");
            Assert.Equal(0, localGenerator.CallCount);
        }
        else
        {
            Assert.Equal(0, externalCalls);
            Assert.True(localGenerator.CallCount > 0, "Expected local fallback embedding generator when upload source egress is denied.");
        }
    }

    private static AdminConfigurationSnapshot CreateExternalRoutingSnapshot(string sourceName, bool allowEgress) =>
        new(
            1,
            [new AdminSourceDto(sourceName, "LocalFolder", ".", "docs", ["group:engineering"], true, DateTimeOffset.UtcNow, allowEgress, DataClassification.Public, false)],
            [],
            [],
            [],
            null,
            [new AdminAiProviderDto("ext-emb", "Embedding", "OpenAI", "https://api.openai.com", "text-embedding-3-small", null, null, false, true, SupportsEmbeddings: true, AuthScheme: "none", IsExternal: true, EmbeddingDimensions: 4)],
            [new AdminIndexProfileDto("docs", "text-embedding-3-small", 4, "english", 400, 512, 50, EmbeddingProviderId: "ext-emb")]);

    private string CreateTempSubdir(string name)
    {
        var path = Path.Combine(_tempRoot, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task<IngestionJob> RunFullSyncAsync(ServiceProvider provider, string sourceName)
    {
        Guid jobId;
        using (var scope = provider.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var res = await mediator.Send(new StartIngestionJobCommand(sourceName));
            Assert.True(res.IsSuccess, res.IsFailure ? res.Error.Message : string.Empty);
            jobId = res.Value;
        }

        var worker = provider.GetRequiredService<IngestionWorker>();
        Assert.True(await worker.ProcessOneJobAsync(CancellationToken.None));

        using var checkScope = provider.CreateScope();
        var job = await checkScope.ServiceProvider.GetRequiredService<IIngestionJobRepository>().GetAsync(jobId);
        Assert.NotNull(job);
        return job;
    }

    private ServiceProvider BuildProvider(
        string sourceName,
        string sourceDir,
        string[]? principals = null,
        CountingEmbeddingGenerator? generator = null,
        bool textFormatEnabled = true,
        int staleSeconds = 300,
        bool throwOnProjectionWrite = false,
        int leaseRenewalSeconds = 60,
        IEmbeddingGenerator<string, Embedding<float>>? customGenerator = null,
        IndexingEventRecorder? eventRecorder = null,
        Action<IServiceCollection>? configureServices = null)
    {
        _createdSources.Add(sourceName);
        var blobDir = Path.Combine(_tempRoot, "blobs");
        var allowedPrincipals = principals ?? ["group:engineering"];

        var dict = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
            ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
            ["Hemou:Ai:Provider"] = "Ollama",
            ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
            ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
            ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
            ["Hemou:Ai:EmbeddingDimensions"] = "4",
            ["Hemou:Ai:Temperature"] = "0.2",
            ["Hemou:DocumentIntelligence:Types:0:Name"] = "Generic",
            ["Hemou:DocumentIntelligence:Types:0:ClassifierRules:0:Kind"] = "FilenameRegex",
            ["Hemou:DocumentIntelligence:Types:0:ClassifierRules:0:Pattern"] = @"\.(md|markdown|txt)$",
            ["Hemou:BlobStore:Provider"] = "LocalFileSystem",
            ["Hemou:BlobStore:LocalRootPath"] = blobDir,
            ["Hemou:BlobStore:GcBatchSize"] = "100",
            ["Hemou:Formats:DefaultMaxBytes"] = "52428800",
            ["Hemou:Formats:ParseTimeoutSeconds"] = "30",
            ["Hemou:Formats:MaxPages"] = "500",
            ["Hemou:Formats:SniffHeadBytes"] = "512",
            ["Hemou:Formats:DeniedExtensions:0"] = ".exe",
            ["Hemou:Formats:DeniedMimeTypes:0"] = "application/x-msdownload",
            ["Hemou:Formats:Rules:0:Name"] = "pdf",
            ["Hemou:Formats:Rules:0:Extensions:0"] = ".pdf",
            ["Hemou:Formats:Rules:0:MimeTypes:0"] = "application/pdf",
            ["Hemou:Formats:Rules:0:Enabled"] = "true",
            ["Hemou:Formats:Rules:0:ParserName"] = "PdfPig",
            ["Hemou:Formats:Rules:1:Name"] = "markdown",
            ["Hemou:Formats:Rules:1:Extensions:0"] = ".md",
            ["Hemou:Formats:Rules:1:MimeTypes:0"] = "text/markdown",
            ["Hemou:Formats:Rules:1:MimeTypes:1"] = "text/plain",
            ["Hemou:Formats:Rules:1:Enabled"] = "true",
            ["Hemou:Formats:Rules:1:ParserName"] = "Markdig",
            ["Hemou:Formats:Rules:2:Name"] = "text",
            ["Hemou:Formats:Rules:2:Extensions:0"] = ".txt",
            ["Hemou:Formats:Rules:2:MimeTypes:0"] = "text/plain",
            ["Hemou:Formats:Rules:2:Enabled"] = textFormatEnabled ? "true" : "false",
            ["Hemou:Formats:Rules:2:ParserName"] = "PlainText",
            ["Hemou:Parsing:HeaderFooterMinPages"] = "3",
            ["Hemou:Parsing:HeaderFooterRepeatThreshold"] = "0.6",
            ["Hemou:Knowledge:TokenCounter:CharsPerToken"] = "3.5",
            ["Hemou:Knowledge:TokenCounter:SafetyMarginRatio"] = "0.05",
            ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
            ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "4",
            ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
            ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
            ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
            ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
            ["Hemou:Ingestion:EnableWorker"] = "false",
            ["Hemou:Ingestion:StaleJobTimeoutSeconds"] = staleSeconds.ToString(),
            ["Hemou:Ingestion:LeaseRenewalIntervalSeconds"] = leaseRenewalSeconds.ToString(),
            ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
            ["Hemou:Ingestion:Sources:0:Name"] = sourceName,
            ["Hemou:Ingestion:Sources:0:Kind"] = "LocalFolder",
            ["Hemou:Ingestion:Sources:0:RootPath"] = sourceDir,
            ["Hemou:Ingestion:Sources:0:IndexProfile"] = "docs"
        };

        for (var i = 0; i < allowedPrincipals.Length; i++)
            dict[$"Hemou:Ingestion:Sources:0:AllowedPrincipals:{i}"] = allowedPrincipals[i];

        var config = new ConfigurationBuilder().AddInMemoryCollection(dict).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouKnowledgeStorage(config);
        services.AddHemouKnowledgeFormats(config);
        services.AddHemouKnowledgeParsing(config);
        services.AddHemouKnowledgeIntelligence(config);
        services.AddHemouKnowledgeClassification(config);
        services.AddHemouKnowledgeExtraction(config);
        services.AddHemouKnowledgeRevisions(config);
        services.AddHemouKnowledgeChunking(config);
        services.AddHemouKnowledgeIngestion(config);
        services.AddHemouRetrieval(config);

        services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(
            customGenerator ?? generator ?? new CountingEmbeddingGenerator(dims: 4));

        services.AddSingleton(eventRecorder ?? new IndexingEventRecorder());

        if (throwOnProjectionWrite)
        {
            services.RemoveAll<IRetrievalProjectionWriter>();
            services.AddScoped<IRetrievalProjectionWriter, ThrowingRetrievalProjectionWriter>();
        }

        configureServices?.Invoke(services);

        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return provider;
    }

    public sealed class CountingEmbeddingGenerator(int dims) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int CallCount { get; private set; }
        public bool ShouldThrow { get; set; }

        public void ResetCount() => CallCount = 0;

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (ShouldThrow)
                throw new HttpRequestException("Simulated embedding outage.");

            CallCount++;
            var list = values.Select(_ =>
            {
                var v = new float[dims];
                v[0] = 0.5f;
                return new Embedding<float>(v);
            }).ToArray();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ThrowingRetrievalProjectionWriter : IRetrievalProjectionWriter
    {
        public Task ReplaceDocumentChunksAsync(
            Guid documentId,
            IReadOnlyList<ChunkProjectionInput> chunks,
            IReadOnlyCollection<string> allowedPrincipals,
            string profileName,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated projection write failure for Decision X1 test.");

        public Task UpdateDocumentAclAsync(
            Guid documentId,
            IReadOnlyCollection<string> allowedPrincipals,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpdateRevisionStatusAsync(
            IReadOnlyCollection<Guid> documentIds,
            bool isCurrentRevision,
            string? documentType = null,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DeleteDocumentChunksAsync(
            Guid documentId,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpsertDocumentMetadataAsync(
            DocumentMetadataProjectionInput metadata,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DeleteDocumentMetadataAsync(
            Guid documentId,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class BlockingEmbeddingGenerator(
        int dims,
        TaskCompletionSource entered,
        TaskCompletionSource cancelled) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }

            var list = values.Select(_ => new Embedding<float>(new float[dims])).ToArray();
            return new GeneratedEmbeddings<Embedding<float>>(list);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    public sealed class IndexingEventRecorder
    {
        public List<DocumentIndexingCompleted> Events { get; } = [];
    }

    public sealed class RecordingIndexingEventHandler(IndexingEventRecorder recorder)
        : INotificationHandler<DocumentIndexingCompleted>
    {
        public ValueTask Handle(DocumentIndexingCompleted notification, CancellationToken cancellationToken)
        {
            recorder.Events.Add(notification);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedRoutingSnapshotProvider(AdminConfigurationSnapshot snapshot) : IAdminConfigurationSnapshotProvider
    {
        public AdminConfigurationSnapshot Current => snapshot;
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeOpenAiEmbeddingHttpClientFactory(Action onCall) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new FakeEmbeddingHandler(onCall), disposeHandler: false);

        private sealed class FakeEmbeddingHandler(Action onCall) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                onCall();
                var body = JsonSerializer.Serialize(new
                {
                    model = "text-embedding-3-small",
                    data = new[] { new { index = 0, embedding = new[] { 0.1f, 0.2f, 0.3f, 0.4f } } }
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                });
            }
        }
    }
}
