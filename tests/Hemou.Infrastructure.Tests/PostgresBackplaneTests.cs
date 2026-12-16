using System.Text.Json;
using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.Workflow;
using Hemou.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class PostgresBackplaneTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync()
    {
        using var sp = BuildHost("All", retrievalCacheEnabled: false);
        sp.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CacheEpochBackplane_AuthoritativeDbEpochFencesImmediately_DoesNotEvictOnUnrelatedCommits_AndCoversCodeAndApiConsumers()
    {
        await using var readerHost = BuildHost("All", retrievalCacheEnabled: true);
        await using var writerHost = BuildHost("Worker", retrievalCacheEnabled: false);

        var cache = readerHost.GetRequiredService<IRetrievalCache>();
        var backplaneState = readerHost.GetRequiredService<IPostgresBackplaneState>();
        var listener = readerHost.GetRequiredService<PostgresBackplaneListener>();
        var epochStore = readerHost.GetRequiredService<IRetrievalCacheEpochStore>();
        var sample = new HybridSearchResult([], false, false, false);

        // Before listener starts, backplane is enabled and disconnected -> cache fails closed
        Assert.True(backplaneState.IsEnabled);
        Assert.False(backplaneState.IsConnected);
        Assert.False(cache.TrySet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", cache.CurrentEpoch, sample));
        Assert.False(cache.TryGet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", out _));

        await listener.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => backplaneState.IsConnected, TimeSpan.FromSeconds(10));

            Assert.True(cache.TrySet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", cache.CurrentEpoch, sample));
            Assert.True(cache.TryGet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", out _));

            var epochBeforeUnrelated = await epochStore.ReadCommittedEpochAsync();

            // (1) Unrelated UoW commit (e.g. chat turn / empty ingestion poll) MUST NOT advance epoch or evict cache
            using (var unrelatedScope = writerHost.CreateScope())
            {
                var uow = unrelatedScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                await uow.BeginAsync();
                await uow.CommitAsync();
            }

            await Task.Delay(200);
            Assert.Equal(epochBeforeUnrelated, await epochStore.ReadCommittedEpochAsync());
            Assert.True(cache.TryGet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", out _));

            // (2) Rolled-back retrieval mutation MUST NOT advance epoch or evict cache
            using (var rollbackScope = writerHost.CreateScope())
            {
                var uow = rollbackScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var tracker = rollbackScope.ServiceProvider.GetRequiredService<IRetrievalCacheMutationTracker>();
                await uow.BeginAsync();
                tracker.MarkDirty("rolled-back-acl");
                await uow.RollbackAsync();
            }

            await Task.Delay(200);
            Assert.Equal(epochBeforeUnrelated, await epochStore.ReadCommittedEpochAsync());
            Assert.True(cache.TryGet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", out _));

            // (3) Committed retrieval/ACL mutation advances authoritative DB epoch -> ZERO stale-hit window (immediate miss!)
            using (var commitScope = writerHost.CreateScope())
            {
                var uow = commitScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var tracker = commitScope.ServiceProvider.GetRequiredService<IRetrievalCacheMutationTracker>();
                await uow.BeginAsync();
                tracker.MarkDirty("admin-source-upsert");
                await uow.CommitAsync();
            }

            // Immediately fenced by authoritative DB epoch without even waiting for NOTIFY delivery
            Assert.False(cache.TryGet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", out _));
            Assert.True((await epochStore.ReadCommittedEpochAsync()) > epochBeforeUnrelated);

            // (4) CodeKnowledgeOutboxConsumer advancing projection/ACL invalidates cache immediately
            Assert.True(cache.TrySet("q-code", ["group:eng"], "f", "code", "embed", "1024:1", cache.CurrentEpoch, sample));
            Assert.True(cache.TryGet("q-code", ["group:eng"], "f", "code", "embed", "1024:1", out _));

            using (var codeScope = writerHost.CreateScope())
            {
                var codeConsumer = codeScope.ServiceProvider.GetServices<IOutboxConsumer>()
                    .OfType<CodeKnowledgeOutboxConsumer>()
                    .Single();
                var aclEvent = new RepositoryAclChangedV1(
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow,
                    "user:admin",
                    Guid.NewGuid().ToString("N"),
                    Guid.NewGuid(),
                    "test-repo",
                    "fp-1",
                    ["group:admin"],
                    [],
                    AclVersion: 1);
                await codeConsumer.ConsumeAsync(new OutboxMessageRecord(
                    1,
                    aclEvent.EventId,
                    aclEvent.OccurredAtUtc,
                    RepositoryAclChangedV1.EventTypeName,
                    1,
                    JsonSerializer.Serialize(aclEvent, WebJson),
                    aclEvent.CorrelationId,
                    0));
            }

            Assert.False(cache.TryGet("q-code", ["group:eng"], "f", "code", "embed", "1024:1", out _));

            // (5) ApiContractsOutboxConsumer advancing ACL invalidates cache immediately
            Assert.True(cache.TrySet("q-api", ["group:eng"], "f", "api_specs", "embed", "1024:1", cache.CurrentEpoch, sample));
            Assert.True(cache.TryGet("q-api", ["group:eng"], "f", "api_specs", "embed", "1024:1", out _));

            using (var apiScope = writerHost.CreateScope())
            {
                var apiConsumer = apiScope.ServiceProvider.GetServices<IOutboxConsumer>()
                    .OfType<ApiContractsOutboxConsumer>()
                    .Single();
                var apiAclEvent = new ApiContractAclChangedV1(
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow,
                    "user:admin",
                    Guid.NewGuid().ToString("N"),
                    Guid.NewGuid(),
                    "test-api",
                    [Guid.NewGuid()],
                    ["group:admin"],
                    AclVersion: 1);
                await apiConsumer.ConsumeAsync(new OutboxMessageRecord(
                    2,
                    apiAclEvent.EventId,
                    apiAclEvent.OccurredAtUtc,
                    ApiContractAclChangedV1.EventTypeName,
                    1,
                    JsonSerializer.Serialize(apiAclEvent, WebJson),
                    apiAclEvent.CorrelationId,
                    0));
            }

            Assert.False(cache.TryGet("q-api", ["group:eng"], "f", "api_specs", "embed", "1024:1", out _));

            // (6) Re-populate cache, then stop listener -> cache immediately fails closed again
            Assert.True(cache.TrySet("q2", ["group:eng"], "f", "docs", "embed", "1024:1", cache.CurrentEpoch, sample));
            Assert.True(cache.TryGet("q2", ["group:eng"], "f", "docs", "embed", "1024:1", out _));

            await listener.StopAsync(CancellationToken.None);
            Assert.False(backplaneState.IsConnected);
            Assert.False(cache.TryGet("q2", ["group:eng"], "f", "docs", "embed", "1024:1", out _));
            Assert.False(cache.TrySet("q2", ["group:eng"], "f", "docs", "embed", "1024:1", cache.CurrentEpoch, sample));
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ApprovalEventsBackplane_WorkerExpiryAndRecovery_ReachApiBroadcasterWithDeterministicEventIds()
    {
        await using var apiHost = BuildHost("Api", retrievalCacheEnabled: false);
        await using var workerHost = BuildHost("Worker", retrievalCacheEnabled: false);

        var apiListener = apiHost.GetRequiredService<PostgresBackplaneListener>();
        var apiBackplaneState = apiHost.GetRequiredService<IPostgresBackplaneState>();
        var apiBroadcaster = apiHost.GetRequiredService<IApprovalEventBroadcaster>();

        await apiListener.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => apiBackplaneState.IsConnected, TimeSpan.FromSeconds(10));

            var expiredRunId = Guid.NewGuid();
            var expiredApprovalId = Guid.NewGuid();
            var staleRunId = Guid.NewGuid();
            var staleApprovalId = Guid.NewGuid();

            await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
            {
                await conn.OpenAsync();
                await conn.ExecuteAsync(
                    """
                    INSERT INTO workflow.workflow_runs
                        (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state, created_at, updated_at, row_version)
                    VALUES
                        (@ExpiredRunId, @Conv1, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{}'::jsonb, now() - interval '2 hours', now() - interval '2 hours', 1),
                        (@StaleRunId, @Conv2, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{}'::jsonb, now() - interval '20 minutes', now() - interval '20 minutes', 1);

                    INSERT INTO workflow.approval_requests
                        (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, approver_principal, status, idempotency_key, payload_hash, execution_intent_recorded_at, expires_at, decided_at, created_at, status_updated_at, row_version)
                    VALUES
                        (@ExpiredApprovalId, @ExpiredRunId, 'create_change_request', 'P-101', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', NULL, 'Pending', @Idem1, @Hash1, NULL, now() - interval '5 minutes', NULL, now() - interval '2 hours', now() - interval '2 hours', 1),
                        (@StaleApprovalId, @StaleRunId, 'create_change_request', 'P-102', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'user:approver-1', 'DispatchPending', @Idem2, @Hash2, now() - interval '10 minutes', now() + interval '1 hour', now() - interval '10 minutes', now() - interval '20 minutes', now() - interval '10 minutes', 2);
                    """,
                    new
                    {
                        ExpiredRunId = expiredRunId,
                        Conv1 = Guid.NewGuid(),
                        ExpiredApprovalId = expiredApprovalId,
                        Idem1 = Guid.NewGuid().ToString("N"),
                        Hash1 = new string('a', 64),
                        StaleRunId = staleRunId,
                        Conv2 = Guid.NewGuid(),
                        StaleApprovalId = staleApprovalId,
                        Idem2 = Guid.NewGuid().ToString("N"),
                        Hash2 = new string('b', 64)
                    });
            }

            try
            {
                using var subCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var received = new Dictionary<Guid, ApprovalStatusChangedEvent>();
                var bothReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                var subscriberTask = Task.Run(async () =>
                {
                    await foreach (var evt in apiBroadcaster.SubscribeAsync(null, subCts.Token))
                    {
                        if (evt.ApprovalId == expiredApprovalId || evt.ApprovalId == staleApprovalId)
                        {
                            received[evt.ApprovalId] = evt;
                            if (received.ContainsKey(expiredApprovalId) && received.ContainsKey(staleApprovalId))
                            {
                                bothReceived.TrySetResult();
                                break;
                            }
                        }
                    }
                }, CancellationToken.None);

                await Task.Delay(100);

                var workerSweep = workerHost.GetRequiredService<ApprovalExpirySweepService>();
                var expiredCount = await workerSweep.SweepOnceAsync(CancellationToken.None);
                Assert.True(expiredCount >= 1);

                await bothReceived.Task.WaitAsync(TimeSpan.FromSeconds(8));
                await subCts.CancelAsync();
                try { await subscriberTask; } catch (OperationCanceledException) { }

                Assert.Equal("Expired", received[expiredApprovalId].Status);
                Assert.Equal($"{expiredApprovalId:N}:2", received[expiredApprovalId].EventId);

                Assert.Equal("AwaitingReauthorization", received[staleApprovalId].Status);
                Assert.Equal($"{staleApprovalId:N}:3", received[staleApprovalId].EventId);
            }
            finally
            {
                await using var cleanupConn = new NpgsqlConnection(postgres.ConnectionString);
                await cleanupConn.OpenAsync();
                await cleanupConn.ExecuteAsync(
                    "DELETE FROM workflow.workflow_runs WHERE id = ANY(@Ids);",
                    new { Ids = new[] { expiredRunId, staleRunId } });
            }
        }
        finally
        {
            await apiListener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ApprovalEventsBackplane_ReconnectReconcilesMissedTransitions_WithDeterministicEventIds()
    {
        await using var apiHost = BuildHost("Api", retrievalCacheEnabled: false);
        await using var workerHost = BuildHost("Worker", retrievalCacheEnabled: false);

        var apiListener = apiHost.GetRequiredService<PostgresBackplaneListener>();
        var apiBackplaneState = apiHost.GetRequiredService<IPostgresBackplaneState>();
        var apiBroadcaster = apiHost.GetRequiredService<IApprovalEventBroadcaster>();

        await apiListener.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => apiBackplaneState.IsConnected, TimeSpan.FromSeconds(10));

        // Disconnect API listener while SSE subscriber stays attached
        await apiListener.StopAsync(CancellationToken.None);
        Assert.False(apiBackplaneState.IsConnected);

        var missedRunId = Guid.NewGuid();
        var missedApprovalId = Guid.NewGuid();
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                INSERT INTO workflow.workflow_runs
                    (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state, created_at, updated_at, row_version)
                VALUES
                    (@RunId, @ConvId, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{}'::jsonb, now() - interval '20 minutes', now() - interval '20 minutes', 1);

                INSERT INTO workflow.approval_requests
                    (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, approver_principal, status, idempotency_key, payload_hash, execution_intent_recorded_at, expires_at, decided_at, created_at, status_updated_at, row_version)
                VALUES
                    (@ApprovalId, @RunId, 'create_change_request', 'P-303', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'user:approver-1', 'DispatchPending', @Idem, @Hash, now() - interval '10 minutes', now() + interval '1 hour', now() - interval '10 minutes', now() - interval '20 minutes', now() - interval '10 minutes', 2);
                """,
                new
                {
                    RunId = missedRunId,
                    ConvId = Guid.NewGuid(),
                    ApprovalId = missedApprovalId,
                    Idem = Guid.NewGuid().ToString("N"),
                    Hash = new string('d', 64)
                });
        }

        try
        {
            using var subCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            ApprovalStatusChangedEvent? reconciledEvent = null;
            var receivedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var subscriberTask = Task.Run(async () =>
            {
                await foreach (var evt in apiBroadcaster.SubscribeAsync(null, subCts.Token))
                {
                    if (evt.ApprovalId == missedApprovalId)
                    {
                        reconciledEvent = evt;
                        receivedTcs.TrySetResult();
                        break;
                    }
                }
            }, CancellationToken.None);

            await Task.Delay(100);

            // Worker sweeps while API listener is disconnected -> NOTIFY is missed
            var workerSweep = workerHost.GetRequiredService<ApprovalExpirySweepService>();
            await workerSweep.SweepOnceAsync(CancellationToken.None);

            // Reconnect API listener -> OnReconnectedAsync must reconcile missed transition
            await apiListener.StartAsync(CancellationToken.None);
            await WaitUntilAsync(() => apiBackplaneState.IsConnected, TimeSpan.FromSeconds(10));

            await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await subCts.CancelAsync();
            try { await subscriberTask; } catch (OperationCanceledException) { }

            Assert.NotNull(reconciledEvent);
            Assert.Equal("AwaitingReauthorization", reconciledEvent!.Status);
            Assert.Equal($"{missedApprovalId:N}:3", reconciledEvent.EventId);
        }
        finally
        {
            await apiListener.StopAsync(CancellationToken.None);
            await using var cleanupConn = new NpgsqlConnection(postgres.ConnectionString);
            await cleanupConn.OpenAsync();
            await cleanupConn.ExecuteAsync(
                "DELETE FROM workflow.workflow_runs WHERE id = @Id;",
                new { Id = missedRunId });
        }
    }

    [Fact]
    public void AclAwareRetrievalCache_WhenDisabled_CurrentEpochMakesZeroDatabaseCalls()
    {
        var countingStore = new CountingEpochStore();
        var cache = new AclAwareRetrievalCache(
            Microsoft.Extensions.Options.Options.Create(new CachingOptions
            {
                RetrievalCacheEnabled = false,
                RetrievalCacheTtlSeconds = 60
            }),
            epochStore: countingStore);

        _ = cache.CurrentEpoch;
        Assert.False(cache.TryGet("q", ["group:eng"], "f", "docs", "embed", "1024:1", out _));
        Assert.False(cache.TrySet("q", ["group:eng"], "f", "docs", "embed", "1024:1", 0, new HybridSearchResult([], false, false, false)));

        Assert.Equal(0, countingStore.ReadCalls);
    }

    [Fact]
    public async Task ApprovalEventsBackplane_KeysetPaginatesMultipleBatches_AndPublishesPreListenTransitions()
    {
        await using var apiHost = BuildHost("Api", retrievalCacheEnabled: false);
        var broadcaster = new RecordingApprovalEventBroadcaster();
        var handler = new ApprovalEventsBackplaneHandler(
            apiHost.GetRequiredService<IServiceScopeFactory>(),
            broadcaster,
            new BackplaneInstanceId(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ApprovalEventsBackplaneHandler>.Instance,
            reconcileBatchSize: 2);

        // Commit 5 transitions AFTER handler construction (hostStartedUtc) and BEFORE initial LISTEN/OnReconnectedAsync
        var baseTransitionUtc = DateTimeOffset.UtcNow.AddSeconds(1);
        var runIds = new List<Guid>();
        var approvalIds = new List<Guid>();

        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            for (var i = 0; i < 5; i++)
            {
                var runId = Guid.NewGuid();
                var approvalId = Guid.NewGuid();
                runIds.Add(runId);
                approvalIds.Add(approvalId);

                await conn.ExecuteAsync(
                    """
                    INSERT INTO workflow.workflow_runs
                        (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state, created_at, updated_at, row_version)
                    VALUES
                        (@RunId, @ConvId, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{}'::jsonb, now(), now(), 1);

                    INSERT INTO workflow.approval_requests
                        (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, status, idempotency_key, payload_hash, expires_at, created_at, status_updated_at, row_version)
                    VALUES
                        (@ApprovalId, @RunId, 'create_change_request', @Target, '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'Expired', @Idem, @Hash, now() - interval '1 minute', now(), @StatusUpdatedAt, 2);
                    """,
                    new
                    {
                        RunId = runId,
                        ConvId = Guid.NewGuid(),
                        ApprovalId = approvalId,
                        Target = $"P-PAGE-{i}",
                        Idem = Guid.NewGuid().ToString("N"),
                        Hash = new string('e', 64),
                        // Deliberately give items 1 & 2 identical timestamps to exercise (status_updated_at, id) tie-breaking
                        StatusUpdatedAt = baseTransitionUtc.AddMilliseconds(i == 2 ? 100 : i * 100)
                    });
            }
        }

        try
        {
            // Initial OnReconnectedAsync must paginate 5 rows across 3 batches (2 + 2 + 1) and publish ALL 5
            await handler.OnReconnectedAsync(CancellationToken.None);

            var received = broadcaster.Events
                .Where(e => approvalIds.Contains(e.ApprovalId))
                .Select(e => e.ApprovalId)
                .Distinct()
                .ToArray();
            Assert.Equal(5, received.Length);
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(postgres.ConnectionString);
            await cleanupConn.OpenAsync();
            await cleanupConn.ExecuteAsync(
                "DELETE FROM workflow.workflow_runs WHERE id = ANY(@Ids);",
                new { Ids = runIds.ToArray() });
        }
    }

    [Fact]
    public async Task PostgresBackplaneListener_RetriesReconciliationWithBackoff_AfterTransientHandlerFailure()
    {
        var flakyHandler = new FlakyApprovalChannelHandler(failCount: 2);
        var state = new PostgresBackplaneState(Microsoft.Extensions.Options.Options.Create(new PostgresBackplaneOptions
        {
            Enabled = true,
            ReconnectInitialDelaySeconds = 1,
            KeepaliveIntervalSeconds = 5
        }));

        await using var listener = new PostgresBackplaneListener(
            Microsoft.Extensions.Options.Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString }),
            Microsoft.Extensions.Options.Options.Create(new PostgresBackplaneOptions
            {
                Enabled = true,
                ReconnectInitialDelaySeconds = 1,
                KeepaliveIntervalSeconds = 5
            }),
            state,
            [flakyHandler],
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PostgresBackplaneListener>.Instance);

        await listener.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => flakyHandler.Succeeded, TimeSpan.FromSeconds(10));
            Assert.Equal(3, flakyHandler.ReconcileAttempts);
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task EfApprovalRequestRepository_ListTransitionedSinceAsync_WorksInSingleQueryWithMaxPoolSize1()
    {
        var runId = Guid.NewGuid();
        var approvalId = Guid.NewGuid();
        var transitionUtc = DateTimeOffset.UtcNow.AddSeconds(2);

        await using (var seedConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await seedConn.OpenAsync();
            await seedConn.ExecuteAsync(
                """
                INSERT INTO workflow.workflow_runs
                    (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state, created_at, updated_at, row_version)
                VALUES
                    (@RunId, @ConvId, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{}'::jsonb, now(), now(), 1);

                INSERT INTO workflow.approval_requests
                    (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, status, idempotency_key, payload_hash, expires_at, created_at, status_updated_at, row_version)
                VALUES
                    (@ApprovalId, @RunId, 'create_change_request', 'P-POOL1', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'Expired', @Idem, @Hash, now() - interval '1 minute', now(), @StatusUpdatedAt, 2);
                """,
                new
                {
                    RunId = runId,
                    ConvId = Guid.NewGuid(),
                    ApprovalId = approvalId,
                    Idem = Guid.NewGuid().ToString("N"),
                    Hash = new string('f', 64),
                    StatusUpdatedAt = transitionUtc
                });
        }

        try
        {
            var pool1ConnStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
            {
                MaxPoolSize = 1,
                Timeout = 5
            }.ConnectionString;

            await using var host = BuildHost("Api", retrievalCacheEnabled: false, connectionStringOverride: pool1ConnStr);
            using var scope = host.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();

            var page = await repo.ListTransitionedSinceAsync(transitionUtc.AddSeconds(-1), Guid.Empty, batchSize: 10);
            Assert.Contains(page, a => a.Id.Value == approvalId);
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(postgres.ConnectionString);
            await cleanupConn.OpenAsync();
            await cleanupConn.ExecuteAsync("DELETE FROM workflow.workflow_runs WHERE id = @Id;", new { Id = runId });
        }
    }

    [Fact]
    public async Task ApprovalEventsBackplane_OverlapLookback_CatchesLateCommitWithLowerIdAtSameTimestamp()
    {
        await using var apiHost = BuildHost("Api", retrievalCacheEnabled: false);
        var broadcaster = new RecordingApprovalEventBroadcaster();
        var handler = new ApprovalEventsBackplaneHandler(
            apiHost.GetRequiredService<IServiceScopeFactory>(),
            broadcaster,
            new BackplaneInstanceId(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ApprovalEventsBackplaneHandler>.Instance,
            reconcileBatchSize: 10);

        var sharedTimestamp = DateTimeOffset.UtcNow.AddSeconds(1);
        var lowerId = Guid.Parse("00000000-0000-4000-8000-000000000001");
        var higherId = Guid.Parse("ffffffff-ffff-4fff-bfff-ffffffffffff");
        var runHigher = Guid.NewGuid();
        var runLower = Guid.NewGuid();

        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                DELETE FROM workflow.approval_requests WHERE id = ANY(@Ids);
                INSERT INTO workflow.workflow_runs
                    (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state, created_at, updated_at, row_version)
                VALUES
                    (@RunHigher, @Conv1, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{}'::jsonb, now(), now(), 1);

                INSERT INTO workflow.approval_requests
                    (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, status, idempotency_key, payload_hash, expires_at, created_at, status_updated_at, row_version)
                VALUES
                    (@HigherId, @RunHigher, 'create_change_request', 'P-HIGH', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'Expired', @Idem1, @Hash1, now() - interval '1 minute', now(), @Ts, 2);
                """,
                new
                {
                    Ids = new[] { lowerId, higherId },
                    RunHigher = runHigher,
                    Conv1 = Guid.NewGuid(),
                    HigherId = higherId,
                    Idem1 = Guid.NewGuid().ToString("N"),
                    Hash1 = new string('1', 64),
                    Ts = sharedTimestamp
                });
        }

        try
        {
            // First reconciliation sees higherId and advances cursor to (sharedTimestamp, higherId)
            await handler.OnReconnectedAsync(CancellationToken.None);
            Assert.Single(broadcaster.Events, e => e.ApprovalId == higherId);

            // Now a concurrent lower-ID transaction commits with the SAME sharedTimestamp!
            await using (var conn2 = new NpgsqlConnection(postgres.ConnectionString))
            {
                await conn2.OpenAsync();
                await conn2.ExecuteAsync(
                    """
                    INSERT INTO workflow.workflow_runs
                        (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state, created_at, updated_at, row_version)
                    VALUES
                        (@RunLower, @Conv2, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{}'::jsonb, now(), now(), 1);

                    INSERT INTO workflow.approval_requests
                        (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, status, idempotency_key, payload_hash, expires_at, created_at, status_updated_at, row_version)
                    VALUES
                        (@LowerId, @RunLower, 'create_change_request', 'P-LOW', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'Expired', @Idem2, @Hash2, now() - interval '1 minute', now(), @Ts, 2);
                    """,
                    new
                    {
                        RunLower = runLower,
                        Conv2 = Guid.NewGuid(),
                        LowerId = lowerId,
                        Idem2 = Guid.NewGuid().ToString("N"),
                        Hash2 = new string('2', 64),
                        Ts = sharedTimestamp
                    });
            }

            // Second reconciliation uses 5s overlap lookback -> catches late-committed lowerId without re-publishing higherId!
            await handler.OnReconnectedAsync(CancellationToken.None);

            var receivedLower = Assert.Single(broadcaster.Events, e => e.ApprovalId == lowerId);
            Assert.Equal($"{lowerId:N}:2", receivedLower.EventId);
            Assert.Single(broadcaster.Events, e => e.ApprovalId == higherId);
            Assert.Contains(broadcaster.Events, e => e.ApprovalId == Guid.Empty && e.Status == "ResyncRequired");
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(postgres.ConnectionString);
            await cleanupConn.OpenAsync();
            await cleanupConn.ExecuteAsync(
                "DELETE FROM workflow.workflow_runs WHERE id = ANY(@Ids);",
                new { Ids = new[] { runHigher, runLower } });
        }
    }

    private ServiceProvider BuildHost(string role, bool retrievalCacheEnabled, string? connectionStringOverride = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Runtime:Role"] = role,
                ["ConnectionStrings:Hemou"] = connectionStringOverride ?? postgres.ConnectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "false",
                ["Hemou:Caching:RetrievalCacheEnabled"] = retrievalCacheEnabled ? "true" : "false",
                ["Hemou:Caching:RetrievalCacheTtlSeconds"] = "60",
                ["Hemou:Backplane:Enabled"] = "true",
                ["Hemou:Backplane:ReconnectInitialDelaySeconds"] = "1",
                ["Hemou:Backplane:KeepaliveIntervalSeconds"] = "5",
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "1024",
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
                ["Hemou:Tools:InternalApiBaseUrl"] = "http://localhost",
                ["Hemou:Workflows:StaleDispatchTimeoutSeconds"] = "120"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouDeployment(config);
        services.AddHemouPersistence(config);
        services.AddHemouCaching(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddHemouAi(config);
        services.AddHemouRetrieval(config);
        services.AddHemouWorkflow(config);
        services.AddSingleton<Hemou.Application.Knowledge.Contracts.ITextTokenCounter, SimpleWordTokenCounter>();
        return services.BuildServiceProvider();
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (predicate())
                return;
            await Task.Delay(25);
        }

        Assert.True(predicate(), $"Condition was not satisfied within {timeout.TotalSeconds:F1}s.");
    }

    private sealed class SimpleWordTokenCounter : Hemou.Application.Knowledge.Contracts.ITextTokenCounter
    {
        public int CountTokens(string text) =>
            string.IsNullOrWhiteSpace(text) ? 0 : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private sealed class CountingEpochStore : IRetrievalCacheEpochStore
    {
        public int ReadCalls { get; private set; }

        public long? ReadCommittedEpoch()
        {
            ReadCalls++;
            return 1;
        }

        public Task<long?> ReadCommittedEpochAsync(CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            return Task.FromResult<long?>(1);
        }

        public Task<long?> AdvanceEpochAndNotifyAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string reason, CancellationToken cancellationToken = default) =>
            Task.FromResult<long?>(2);

        public Task<long?> AdvanceEpochAndNotifyAsync(string reason, CancellationToken cancellationToken = default) =>
            Task.FromResult<long?>(2);
    }

    private sealed class FlakyApprovalChannelHandler(int failCount) : IPostgresBackplaneChannelHandler
    {
        private int _attempts;

        public string Channel => PostgresBackplaneChannels.ApprovalEvents;

        public int ReconcileAttempts => Volatile.Read(ref _attempts);

        public bool Succeeded { get; private set; }

        public Task HandleNotificationAsync(string payload, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task OnReconnectedAsync(CancellationToken cancellationToken)
        {
            var attempt = Interlocked.Increment(ref _attempts);
            if (attempt <= failCount)
                throw new InvalidOperationException($"Simulated transient DB failure #{attempt}.");

            Succeeded = true;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingApprovalEventBroadcaster : IApprovalEventBroadcaster
    {
        public List<ApprovalStatusChangedEvent> Events { get; } = [];

        public void Publish(ApprovalStatusChangedEvent evt) => Events.Add(evt);

        public IAsyncEnumerable<ApprovalStatusChangedEvent> SubscribeAsync(
            string? lastEventId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
