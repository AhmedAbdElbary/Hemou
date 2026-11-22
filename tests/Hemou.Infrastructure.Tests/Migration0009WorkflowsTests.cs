using Dapper;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0009WorkflowsTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private ServiceProvider _provider = null!;

    public Task InitializeAsync()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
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
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouRetrieval(config);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task Migration0009_CreatesWorkflowTables_WithoutTokenColumns()
    {
        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();

        var tables = (await conn.QueryAsync<string>(
            """
            SELECT table_schema || '.' || table_name
            FROM information_schema.tables
            WHERE table_schema = 'workflow'
            ORDER BY table_name;
            """)).ToArray();

        Assert.Contains("workflow.workflow_runs", tables);
        Assert.Contains("workflow.workflow_steps", tables);
        Assert.Contains("workflow.approval_requests", tables);

        var columns = (await conn.QueryAsync<string>(
            """
            SELECT column_name
            FROM information_schema.columns
            WHERE table_schema = 'workflow';
            """)).ToArray();

        Assert.DoesNotContain(columns, c => c.Contains("token", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("idempotency_key", columns);
        Assert.Contains("target_version_etag", columns);
        Assert.Contains("execution_intent_recorded_at", columns);
        Assert.Contains("row_version", columns);
    }

    [Fact]
    public async Task Migration0009_EnforcesUniqueIdempotencyKey_ForeignKeys_AndStatusChecks()
    {
        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();

        var runId = Guid.NewGuid();
        var conversationId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO workflow.workflow_runs (id, conversation_id, requester_principal, status)
            VALUES (@RunId, @ConversationId, 'user:engineer-1', 'WaitingForApproval');
            """,
            new { RunId = runId, ConversationId = conversationId });

        var idempotencyKey = $"idem-{Guid.NewGuid():N}";
        var hash = new string('a', 64);

        await conn.ExecuteAsync(
            """
            INSERT INTO workflow.approval_requests (
                id, workflow_run_id, tool_name, target_resource, requester_principal,
                status, idempotency_key, payload_hash, expires_at
            )
            VALUES (
                @Id, @RunId, 'create_change_request', 'CR-NEW', 'user:engineer-1',
                'Pending', @Key, @Hash, now() + interval '1 hour'
            );
            """,
            new { Id = Guid.NewGuid(), RunId = runId, Key = idempotencyKey, Hash = hash });

        // Duplicate idempotency_key must fail with 23505 (unique_violation)
        var uniqueEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO workflow.approval_requests (
                    id, workflow_run_id, tool_name, target_resource, requester_principal,
                    status, idempotency_key, payload_hash, expires_at
                )
                VALUES (
                    @Id, @RunId, 'create_change_request', 'CR-NEW-2', 'user:engineer-1',
                    'Pending', @Key, @Hash, now() + interval '1 hour'
                );
                """,
                new { Id = Guid.NewGuid(), RunId = runId, Key = idempotencyKey, Hash = hash }));
        Assert.Equal("23505", uniqueEx.SqlState);

        // Orphan approval_request must fail FK with 23503 (foreign_key_violation)
        var fkEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO workflow.approval_requests (
                    id, workflow_run_id, tool_name, target_resource, requester_principal,
                    status, idempotency_key, payload_hash, expires_at
                )
                VALUES (
                    @Id, @MissingRunId, 'create_change_request', 'CR-NEW', 'user:engineer-1',
                    'Pending', @Key, @Hash, now() + interval '1 hour'
                );
                """,
                new { Id = Guid.NewGuid(), MissingRunId = Guid.NewGuid(), Key = $"idem-{Guid.NewGuid():N}", Hash = hash }));
        Assert.Equal("23503", fkEx.SqlState);

        // Invalid status must fail CHECK with 23514 (check_violation)
        var checkEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO workflow.approval_requests (
                    id, workflow_run_id, tool_name, target_resource, requester_principal,
                    status, idempotency_key, payload_hash, expires_at
                )
                VALUES (
                    @Id, @RunId, 'create_change_request', 'CR-NEW', 'user:engineer-1',
                    'BogusStatus', @Key, @Hash, now() + interval '1 hour'
                );
                """,
                new { Id = Guid.NewGuid(), RunId = runId, Key = $"idem-{Guid.NewGuid():N}", Hash = hash }));
        Assert.Equal("23514", checkEx.SqlState);
    }
}
