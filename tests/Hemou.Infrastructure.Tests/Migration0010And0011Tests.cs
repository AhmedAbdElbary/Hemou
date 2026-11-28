using Dapper;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0010And0011Tests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m6_mig_{Guid.NewGuid():N}";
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
    public async Task Migration0010_HasGenesisRow_AndRejectsUpdateDeleteTruncate()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var genesisCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.audit_entries WHERE sequence_number = 0 AND action_type = 'Genesis';");
        Assert.Equal(1, genesisCount);

        var updateEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync("UPDATE audit.audit_entries SET actor_principal = 'tampered' WHERE sequence_number = 0;"));
        Assert.Contains("append-only", updateEx.Message, StringComparison.OrdinalIgnoreCase);

        var deleteEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync("DELETE FROM audit.audit_entries WHERE sequence_number = 0;"));
        Assert.Contains("append-only", deleteEx.Message, StringComparison.OrdinalIgnoreCase);

        var truncateEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync("TRUNCATE TABLE audit.audit_entries, audit.audit_payloads;"));
        Assert.Contains("append-only", truncateEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Migration0010_EnforcesUniqueConsumerEventDedupe()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var eventId = Guid.NewGuid();
        var inserted = await conn.ExecuteAsync(
            """
            INSERT INTO hemou_meta.outbox_consumer_dedupe (consumer_name, event_id)
            VALUES ('audit-consumer', @eventId)
            ON CONFLICT (consumer_name, event_id) DO NOTHING;
            """,
            new { eventId });
        Assert.Equal(1, inserted);

        var duplicate = await conn.ExecuteAsync(
            """
            INSERT INTO hemou_meta.outbox_consumer_dedupe (consumer_name, event_id)
            VALUES ('audit-consumer', @eventId)
            ON CONFLICT (consumer_name, event_id) DO NOTHING;
            """,
            new { eventId });
        Assert.Equal(0, duplicate);
    }

    [Fact]
    public async Task Migration0011_CreatesFeedbackAndEvaluationTables()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var tables = (await conn.QueryAsync<string>(
            """
            SELECT table_schema || '.' || table_name
            FROM information_schema.tables
            WHERE table_schema IN ('conversation', 'evaluation')
            ORDER BY table_schema, table_name;
            """)).ToArray();

        Assert.Contains("conversation.message_feedback", tables);
        Assert.Contains("evaluation.eval_runs", tables);
        Assert.Contains("evaluation.eval_results", tables);
    }
}
