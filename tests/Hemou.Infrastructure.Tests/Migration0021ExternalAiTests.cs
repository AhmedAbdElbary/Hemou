using Dapper;
using DbUp;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0021ExternalAiTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m12_mig_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;

        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("CREATE SCHEMA IF NOT EXISTS hemou_meta;");
        }

        var pre0021Result = DeployChanges.To
            .PostgresqlDatabase(_connectionString)
            .WithScriptsEmbeddedInAssembly(
                typeof(DbMigrationRunner).Assembly,
                IsPre0021Migration)
            .JournalToPostgresqlTable("hemou_meta", "schemaversions")
            .WithTransactionPerScript()
            .Build()
            .PerformUpgrade();

        if (!pre0021Result.Successful)
            throw new InvalidOperationException("Pre-0021 migration setup failed.", pre0021Result.Error);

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
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await using var adminConn = new NpgsqlConnection(postgres.ConnectionString);
        await adminConn.OpenAsync();
        await adminConn.ExecuteAsync(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
            new { dbName = _dbName });
        await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");
    }

    private static bool IsPre0021Migration(string resourceName)
    {
        const string marker = ".Persistence.Migrations.";
        var markerIndex = resourceName.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
            return false;

        var scriptName = resourceName[(markerIndex + marker.Length)..];
        return scriptName.Length >= 5 && string.CompareOrdinal(scriptName[..5], "0021_") < 0;
    }

    [Fact]
    public async Task Migration0021_NullsNonConformingLegacySecretRefs_PreservesValidRefs_AndIsIdempotent()
    {
        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            await InsertLegacyProviderAsync(conn, "legacy-colon", "AzureOpenAI:ApiKey");
            await InsertLegacyProviderAsync(conn, "legacy-raw", "sk-raw123");
            await InsertLegacyProviderAsync(conn, "legacy-spaces", "my key with spaces");
            await InsertLegacyProviderAsync(conn, "legacy-traversal", "file:../secret");
            await InsertLegacyProviderAsync(conn, "legacy-good-env", "env:GOOD_REF");
            await InsertLegacyProviderAsync(conn, "legacy-good-file", "file:good/key_1.txt");
        }

        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();

        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var rows = (await conn.QueryAsync<(string Id, string? SecretRef)>(
                "SELECT id, secret_ref FROM hemou_meta.admin_ai_providers ORDER BY id;"))
                .ToDictionary(r => r.Id, r => r.SecretRef);

            Assert.Null(rows["legacy-colon"]);
            Assert.Null(rows["legacy-raw"]);
            Assert.Null(rows["legacy-spaces"]);
            Assert.Null(rows["legacy-traversal"]);
            Assert.Equal("env:GOOD_REF", rows["legacy-good-env"]);
            Assert.Equal("file:good/key_1.txt", rows["legacy-good-file"]);

            var badInsert = await Assert.ThrowsAsync<PostgresException>(() =>
                conn.ExecuteAsync(
                    """
                    INSERT INTO hemou_meta.admin_ai_providers (id, role, provider, endpoint, model, secret_ref, is_active)
                    VALUES ('bad-1', 'Embedding', 'OpenAI', 'https://api.openai.com', 'text-embedding-3-small', 'sk-raw123', true);
                    """));
            Assert.Equal("23514", badInsert.SqlState);

            var script0021 = ReadEmbeddedMigration0021();
            await conn.ExecuteAsync(script0021);
        }
    }

    private static Task InsertLegacyProviderAsync(NpgsqlConnection conn, string id, string? secretRef) =>
        conn.ExecuteAsync(
            """
            INSERT INTO hemou_meta.admin_ai_providers (id, role, provider, endpoint, model, secret_ref, is_active)
            VALUES (@id, 'Embedding', 'OpenAI', 'https://api.openai.com', 'text-embedding-3-small', @secretRef, true);
            """,
            new { id, secretRef });

    private static string ReadEmbeddedMigration0021()
    {
        var assembly = typeof(DbMigrationRunner).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith("0021_external_ai_ingestion_providers.sql", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
