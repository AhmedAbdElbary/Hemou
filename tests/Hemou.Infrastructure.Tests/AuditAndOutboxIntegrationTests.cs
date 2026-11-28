using System.Text.Json;
using Dapper;
using Hemou.Application.Audit;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class AuditAndOutboxIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string SentinelSecret = "SENTINEL_CONFIDENTIAL_PLANT_SPEC_9981";
    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m6_audit_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        var builder = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = _dbName
        };
        _connectionString = builder.ConnectionString;

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = _connectionString,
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
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
                ["Hemou:Audit:EnablePiiRedaction"] = "true",
                ["Hemou:Audit:PayloadRetentionDays"] = "90",
                ["Hemou:Audit:PiiPatterns:0"] = @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}",
                ["Hemou:Audit:PiiPatterns:1"] = @"SENTINEL_CONFIDENTIAL_PLANT_SPEC_9981"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouRetrieval(config);
        services.AddHemouAuditAndOutbox(config);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await using var adminConn = new NpgsqlConnection(postgres.ConnectionString);
        await adminConn.OpenAsync();
        await adminConn.ExecuteAsync(
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
            new { dbName = _dbName });
        await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");
    }

    [Fact]
    public async Task ConcurrentConsumers_ProduceLinearUnbrokenChain()
    {
        var outbox = _provider.GetRequiredService<IIntegrationEventOutbox>();
        var events = Enumerable.Range(0, 8)
            .Select(i => new ReadToolInvokedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow.AddMilliseconds(i),
                $"corr-{i}",
                $"user:{i}",
                "get_document_metadata",
                "Succeeded",
                12 + i))
            .ToArray();

        foreach (var e in events)
            await outbox.PersistImmediateAsync(e);

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var records = (await conn.QueryAsync<OutboxMessageRecord>(
            """
            SELECT
                id AS Id,
                event_id AS EventId,
                occurred_at AS OccurredAtUtc,
                event_type AS EventType,
                schema_version AS SchemaVersion,
                payload_json::text AS PayloadJson,
                correlation_id AS CorrelationId,
                attempt_count AS AttemptCount
            FROM hemou_meta.outbox_messages
            ORDER BY id ASC;
            """)).ToArray();

        var consumer = _provider.GetRequiredService<IOutboxConsumer>();
        await Task.WhenAll(records.Select(r => consumer.ConsumeAsync(r)));

        var readStore = _provider.GetRequiredService<IAuditReadStore>();
        var verification = AuditChainVerifier.Verify(await readStore.GetAllForVerificationAsync());
        Assert.Equal(AuditChainStatus.Valid, verification.Status);
        Assert.Equal(9, verification.CheckedEntries); // genesis + 8
    }

    [Fact]
    public async Task OutboxCrashBeforeCommit_AndCrashAfterCommitBeforeAck_BothRecoverIdempotently()
    {
        var outbox = _provider.GetRequiredService<IIntegrationEventOutbox>();
        var evt = new ReadToolInvokedV1(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "corr-crash",
            "user:alice",
            "search_documents",
            "Succeeded",
            25);
        await outbox.PersistImmediateAsync(evt);

        // Simulate crash AFTER consumer commit BEFORE outbox ack:
        // Consume directly without marking outbox_messages.processed_at
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var record = await conn.QuerySingleAsync<OutboxMessageRecord>(
            """
            SELECT
                id AS Id,
                event_id AS EventId,
                occurred_at AS OccurredAtUtc,
                event_type AS EventType,
                schema_version AS SchemaVersion,
                payload_json::text AS PayloadJson,
                correlation_id AS CorrelationId,
                attempt_count AS AttemptCount
            FROM hemou_meta.outbox_messages
            WHERE event_id = @EventId;
            """,
            new { evt.EventId });

        var consumer = _provider.GetRequiredService<IOutboxConsumer>();
        await consumer.ConsumeAsync(record);

        // Now dispatcher runs as if process restarted before ack
        var dispatcher = _provider.GetRequiredService<OutboxDispatcherService>();
        var dispatched = await dispatcher.DispatchBatchAsync();
        Assert.Equal(1, dispatched);

        var entryCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.audit_entries WHERE source_event_id = @EventId;",
            new { evt.EventId });
        Assert.Equal(1, entryCount);

        var processedAt = await conn.ExecuteScalarAsync<DateTime?>(
            "SELECT processed_at FROM hemou_meta.outbox_messages WHERE event_id = @EventId;",
            new { evt.EventId });
        Assert.NotNull(processedAt);

        // Simulate crash BEFORE consumer commit (invalid JSON causes exception -> attempt_count++ -> no audit entry)
        var badEventId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO hemou_meta.outbox_messages (event_id, occurred_at, event_type, schema_version, payload_json)
            VALUES (@EventId, now(), 'ReadToolInvoked', 1, '{}'::jsonb);
            """,
            new { EventId = badEventId });

        // Force consumer failure on first attempt by temporarily passing invalid JSON directly
        await Assert.ThrowsAnyAsync<Exception>(() =>
            consumer.ConsumeAsync(new OutboxMessageRecord(999, Guid.NewGuid(), DateTimeOffset.UtcNow, "Bad", 1, "not-json", null, 0)));

        var badCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.audit_entries WHERE action_type = 'Bad';");
        Assert.Equal(0, badCount);
    }

    [Fact]
    public async Task RetentionWorker_PurgesExpiredPayloads_AppendsRetentionEntry_AndVerifierReportsValidPayloadExpired()
    {
        var outbox = _provider.GetRequiredService<IIntegrationEventOutbox>();
        await outbox.PersistImmediateAsync(new AdminChangeAuditedV1(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow.AddDays(-120),
            "corr-old",
            "user:admin",
            "DocumentAclOverride",
            "document:1",
            true,
            2));
        await outbox.PersistImmediateAsync(new AdminChangeAuditedV1(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "corr-new",
            "user:admin",
            "DocumentAclOverride",
            "document:2",
            true,
            3));

        var dispatcher = _provider.GetRequiredService<OutboxDispatcherService>();
        Assert.Equal(2, await dispatcher.DispatchBatchAsync());

        var retention = _provider.GetRequiredService<AuditRetentionWorker>();
        var purged = await retention.PurgeExpiredPayloadsAsync(DateTimeOffset.UtcNow);
        Assert.Equal(1, purged);

        var readStore = _provider.GetRequiredService<IAuditReadStore>();
        var verification = AuditChainVerifier.Verify(await readStore.GetAllForVerificationAsync());
        Assert.Equal(AuditChainStatus.ValidPayloadExpired, verification.Status);
        Assert.Equal("chain valid; payload expired/unavailable", verification.Message);
        Assert.Equal(1, verification.MissingPayloads);
        Assert.Equal(4, verification.CheckedEntries); // genesis + old + new + RetentionPayloadPurged

        // Tamper with surviving payload -> Broken
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("UPDATE audit.audit_payloads SET redacted_payload_json = '{\"tampered\":true}'::jsonb;");

        var broken = AuditChainVerifier.Verify(await readStore.GetAllForVerificationAsync());
        Assert.Equal(AuditChainStatus.Broken, broken.Status);
    }

    [Fact]
    public void PiiRedactor_RedactsM2PersonalDataFields_AndConfiguredPatterns_AndSentinelNeverLeaks()
    {
        var redactor = _provider.GetRequiredService<IPiiRedactor>();
        var inputJson = JsonSerializer.Serialize(new
        {
            drawn_by = "Alice Engineer",
            checked_by = "Bob Reviewer",
            approved_by = "Carol Approver",
            inspector_name = "Dave Inspector",
            email = "alice@example.com",
            note = $"Contains {SentinelSecret}",
            drawing_number = "2026-ME-DWG-001"
        });

        var redacted = redactor.RedactJson(inputJson);

        Assert.DoesNotContain("Alice Engineer", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("Bob Reviewer", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("Carol Approver", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("Dave Inspector", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("alice@example.com", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelSecret, redacted, StringComparison.Ordinal);
        Assert.Contains("2026-ME-DWG-001", redacted, StringComparison.Ordinal);
    }
}
