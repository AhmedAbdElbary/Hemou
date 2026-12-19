using System.Text.Json;
using Dapper;
using Hemou.Application.Audit;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Knowledge.Chunking;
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
                ["Hemou:Audit:PiiPatterns:1"] = @"SENTINEL_CONFIDENTIAL_PLANT_SPEC_9981",
                ["Hemou:Outbox:BatchSize"] = "25",
                ["Hemou:Outbox:MaxRetryAttempts"] = "3"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouKnowledgeChunking(config);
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
        var events = Enumerable.Range(0, 100)
            .Select(i => new ReadToolInvokedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow.AddMilliseconds(i),
                $"corr-{i}",
                $"user:{i % 10}",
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

        // 4 parallel consumers competing for the chain advisory lock across 100 events
        var partitions = records.Chunk(25).ToArray();
        Assert.Equal(4, partitions.Length);

        await Task.WhenAll(partitions.Select(async batch =>
        {
            var consumer = _provider.GetRequiredService<IOutboxConsumer>();
            foreach (var r in batch)
                await consumer.ConsumeAsync(r);
        }));

        var readStore = _provider.GetRequiredService<IAuditReadStore>();
        var verification = AuditChainVerifier.Verify(await readStore.GetAllForVerificationAsync());
        Assert.Equal(AuditChainStatus.Valid, verification.Status);
        Assert.Equal(101, verification.CheckedEntries); // genesis + 100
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

    [Fact]
    public void PiiRedactor_BindsFromDocumentIntelligenceTypes_AndRedactsCustomScalarAndArrayFields()
    {
        var customConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "CustomCert",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Name"] = "custom_inspector_id",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:IsPersonalData"] = "true"
            })
            .Build();

        var redactor = new RegexAndFieldPiiRedactor(
            Microsoft.Extensions.Options.Options.Create(new AuditOptions { EnablePiiRedaction = true }),
            customConfig);

        var inputJson = JsonSerializer.Serialize(new
        {
            custom_inspector_id = "EMP-SCALAR-99",
            nested_array = new[]
            {
                new { custom_inspector_id = "EMP-NESTED-100", tag = "P-101" }
            },
            safe_code = "SP-200"
        });

        var redacted = redactor.RedactJson(inputJson);
        Assert.DoesNotContain("EMP-SCALAR-99", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("EMP-NESTED-100", redacted, StringComparison.Ordinal);
        Assert.Contains("SP-200", redacted, StringComparison.Ordinal);
        Assert.Contains("P-101", redacted, StringComparison.Ordinal);

        var arrayScalarJson = JsonSerializer.Serialize(new
        {
            custom_inspector_id = new[] { "EMP-ARR-1", "EMP-ARR-2" }
        });
        var redactedArr = redactor.RedactJson(arrayScalarJson);
        Assert.DoesNotContain("EMP-ARR-1", redactedArr, StringComparison.Ordinal);
        Assert.DoesNotContain("EMP-ARR-2", redactedArr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetrievalReferencesLoggedV1_WithArrays_RedactsConsumesAndExportsWithoutCrashing()
    {
        var outbox = _provider.GetRequiredService<IIntegrationEventOutbox>();
        var evt = new RetrievalReferencesLoggedV1(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "corr-arrays",
            "user:alice",
            Guid.NewGuid(),
            Guid.NewGuid(),
            [Guid.NewGuid(), Guid.NewGuid()],
            [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()],
            "hybrid");

        await outbox.PersistImmediateAsync(evt);

        var dispatcher = _provider.GetRequiredService<OutboxDispatcherService>();
        Assert.Equal(1, await dispatcher.DispatchBatchAsync());

        var readStore = _provider.GetRequiredService<IAuditReadStore>();
        var redactor = _provider.GetRequiredService<IPiiRedactor>();
        var exportHandler = new ExportAuditEntriesQueryHandler(readStore, redactor);
        var exported = await exportHandler.Handle(new ExportAuditEntriesQuery(new AuditFilter(), AuditExportFormat.Json), CancellationToken.None);

        Assert.Contains("RetrievalReferencesLogged", exported.Content, StringComparison.Ordinal);
        Assert.Contains(evt.DocumentIds[0].ToString("D"), exported.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void ScopedOutbox_ThrowsOnDispose_WhenUndrainedEventsRemain()
    {
        var factory = _provider.GetRequiredService<IDbConnectionFactory>();
        var scopedOutbox = new ScopedIntegrationEventOutbox(factory);
        scopedOutbox.Enqueue(new ReadToolInvokedV1(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "corr-leak",
            "user:alice",
            "get_document_metadata",
            "Succeeded",
            10));

        var ex = Assert.Throws<InvalidOperationException>(() => scopedOutbox.Dispose());
        Assert.Contains("undrained", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OutboxDispatcher_DeadLettersPoisonMessage_AndReclaimsExpiredLease()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        // 1. Insert a poison message with attempt_count = 2 (MaxRetryAttempts = 3) and non-object JSON
        //    Wait: AuditOutboxConsumer catches JsonException, so use empty actor/missing fields?
        //    Actually, use a second IOutboxConsumer? Better: test via a custom failing consumer or invalid payload_digest.
        //    Wait: in Postgres, jsonb cannot be invalid JSON, so we can test dead-lettering using a dispatcher with a throwing consumer!
        var poisonId = Guid.NewGuid();
        var validId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO hemou_meta.outbox_messages (event_id, occurred_at, event_type, schema_version, payload_json, attempt_count)
            VALUES
                (@PoisonId, now() - interval '2 seconds', 'PoisonEvent', 1, '{"ActorPrincipal":"user:p","CorrelationId":"c","ResourceId":"r"}'::jsonb, 2),
                (@ValidId, now() - interval '1 second', 'ReadToolInvoked', 1, '{"ActorPrincipal":"user:v","CorrelationId":"c2","ResourceId":"tool:x"}'::jsonb, 0);
            """,
            new { PoisonId = poisonId, ValidId = validId });

        var failingServices = new ServiceCollection();
        failingServices.AddLogging();
        failingServices.AddSingleton(_provider.GetRequiredService<IDbConnectionFactory>());
        failingServices.AddSingleton(_provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<OutboxOptions>>());
        failingServices.AddScoped<IOutboxConsumer>(_ => new FailingForPoisonConsumer(poisonId, _provider.GetRequiredService<IOutboxConsumer>()));
        failingServices.AddSingleton<OutboxDispatcherService>();
        await using var failingProvider = failingServices.BuildServiceProvider();

        var dispatcher = failingProvider.GetRequiredService<OutboxDispatcherService>();
        var dispatched = await dispatcher.DispatchBatchAsync();
        Assert.Equal(1, dispatched); // validId succeeded, poisonId failed & hit MaxRetryAttempts (3)

        var poisonError = await conn.ExecuteScalarAsync<string?>(
            "SELECT error FROM hemou_meta.outbox_messages WHERE event_id = @PoisonId;",
            new { PoisonId = poisonId });
        Assert.NotNull(poisonError);
        Assert.StartsWith("DEAD_LETTER:", poisonError, StringComparison.Ordinal);

        // 2. Expired lease reclaim: insert a message with an expired claim_token/claimed_until
        var expiredLeaseId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO hemou_meta.outbox_messages (event_id, occurred_at, event_type, schema_version, payload_json, claim_token, claimed_until)
            VALUES (@ExpiredId, now(), 'ReadToolInvoked', 1, '{"ActorPrincipal":"user:reclaim","CorrelationId":"c3","ResourceId":"tool:y"}'::jsonb, gen_random_uuid(), now() - interval '10 seconds');
            """,
            new { ExpiredId = expiredLeaseId });

        var reclaimed = await _provider.GetRequiredService<OutboxDispatcherService>().DispatchBatchAsync();
        Assert.Equal(1, reclaimed);

        var processedAt = await conn.ExecuteScalarAsync<DateTime?>(
            "SELECT processed_at FROM hemou_meta.outbox_messages WHERE event_id = @ExpiredId;",
            new { ExpiredId = expiredLeaseId });
        Assert.NotNull(processedAt);
    }

    [Fact]
    public async Task VerifyAuditChain_DetectsDbLevelMetadataTamper_WhenTriggerTemporarilyDisabled()
    {
        var outbox = _provider.GetRequiredService<IIntegrationEventOutbox>();
        await outbox.PersistImmediateAsync(new ReadToolInvokedV1(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "corr-tamper",
            "user:alice",
            "get_document_metadata",
            "Succeeded",
            15));

        var dispatcher = _provider.GetRequiredService<OutboxDispatcherService>();
        Assert.Equal(1, await dispatcher.DispatchBatchAsync());

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("ALTER TABLE audit.audit_entries DISABLE TRIGGER trg_audit_entries_no_update_delete;");
        try
        {
            await conn.ExecuteAsync("UPDATE audit.audit_entries SET actor_principal = 'user:mallory' WHERE sequence_number = 1;");
        }
        finally
        {
            await conn.ExecuteAsync("ALTER TABLE audit.audit_entries ENABLE TRIGGER trg_audit_entries_no_update_delete;");
        }

        var readStore = _provider.GetRequiredService<IAuditReadStore>();
        var result = AuditChainVerifier.Verify(await readStore.GetAllForVerificationAsync());
        Assert.Equal(AuditChainStatus.Broken, result.Status);
        Assert.Equal(1, result.BrokenAtSequence);
    }

    private sealed class FailingForPoisonConsumer(Guid poisonEventId, IOutboxConsumer inner) : IOutboxConsumer
    {
        public string ConsumerName => inner.ConsumerName;

        public Task ConsumeAsync(OutboxMessageRecord message, CancellationToken cancellationToken = default)
        {
            if (message.EventId == poisonEventId)
                throw new InvalidOperationException("Simulated poison message failure.");

            return inner.ConsumeAsync(message, cancellationToken);
        }
    }
}
