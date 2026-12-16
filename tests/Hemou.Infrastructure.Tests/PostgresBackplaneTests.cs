using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Deployment;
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
public sealed class PostgresBackplaneTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task CacheEpochBackplane_CommitOnSplitHost_InvalidatesCacheOnListenerHost_AndFailsClosedWhenDisconnected()
    {
        await using var readerHost = BuildHost("All", retrievalCacheEnabled: true);
        await using var writerHost = BuildHost("Worker", retrievalCacheEnabled: false);

        var cache = readerHost.GetRequiredService<IRetrievalCache>();
        var backplaneState = readerHost.GetRequiredService<IPostgresBackplaneState>();
        var listener = readerHost.GetRequiredService<PostgresBackplaneListener>();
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

            // A rolled-back transaction on the writer host MUST NOT notify or invalidate readerHost's cache
            using (var rollbackScope = writerHost.CreateScope())
            {
                var uow = rollbackScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var notifier = rollbackScope.ServiceProvider.GetRequiredService<IPostgresBackplaneNotifier>();
                await uow.BeginAsync();
                await notifier.NotifyAsync(PostgresBackplaneChannels.CacheEpoch, "rolled-back");
                await uow.RollbackAsync();
            }

            await Task.Delay(250);
            Assert.True(cache.TryGet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", out _));

            // A committed UoW on the split Worker host emits pg_notify('hemou_cache_epoch', ...) and invalidates readerHost's cache
            var epochBeforeCommit = cache.CurrentEpoch;
            using (var commitScope = writerHost.CreateScope())
            {
                var uow = commitScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                await uow.BeginAsync();
                await uow.CommitAsync();
            }

            await WaitUntilAsync(() => cache.CurrentEpoch > epochBeforeCommit, TimeSpan.FromSeconds(5));
            Assert.False(cache.TryGet("q1", ["group:eng"], "f", "docs", "embed", "1024:1", out _));

            // Re-populate cache, then stop listener -> cache immediately fails closed again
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
    public async Task ApprovalEventsBackplane_WorkerExpiryAndRecovery_ReachApiBroadcasterSubscriber()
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
                        (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, approver_principal, status, idempotency_key, payload_hash, execution_intent_recorded_at, expires_at, decided_at, created_at, row_version)
                    VALUES
                        (@ExpiredApprovalId, @ExpiredRunId, 'create_change_request', 'P-101', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', NULL, 'Pending', @Idem1, @Hash1, NULL, now() - interval '5 minutes', NULL, now() - interval '2 hours', 1),
                        (@StaleApprovalId, @StaleRunId, 'create_change_request', 'P-102', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'user:approver-1', 'DispatchPending', @Idem2, @Hash2, now() - interval '10 minutes', now() + interval '1 hour', now() - interval '10 minutes', now() - interval '20 minutes', 2);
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

                // Give the subscription channel a moment to register before Worker sweeps
                await Task.Delay(100);

                var workerSweep = workerHost.GetRequiredService<ApprovalExpirySweepService>();
                var expiredCount = await workerSweep.SweepOnceAsync(CancellationToken.None);
                Assert.True(expiredCount >= 1);

                await bothReceived.Task.WaitAsync(TimeSpan.FromSeconds(8));
                await subCts.CancelAsync();
                try { await subscriberTask; } catch (OperationCanceledException) { }

                Assert.Equal("Expired", received[expiredApprovalId].Status);
                Assert.Equal("AwaitingReauthorization", received[staleApprovalId].Status);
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

    private ServiceProvider BuildHost(string role, bool retrievalCacheEnabled)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Runtime:Role"] = role,
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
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
}
