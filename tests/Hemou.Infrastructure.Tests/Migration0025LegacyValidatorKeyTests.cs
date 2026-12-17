using System.Text.Json;
using Dapper;
using DbUp;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0025LegacyValidatorKeyTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m0025_mig_{Guid.NewGuid():N}";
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

        var pre0025Result = DeployChanges.To
            .PostgresqlDatabase(_connectionString)
            .WithScriptsEmbeddedInAssembly(
                typeof(DbMigrationRunner).Assembly,
                IsPre0025TransactionalMigration)
            .JournalToPostgresqlTable("hemou_meta", "schemaversions")
            .WithTransactionPerScript()
            .Build()
            .PerformUpgrade();

        if (!pre0025Result.Successful)
            throw new InvalidOperationException("Pre-0025 migration setup failed.", pre0025Result.Error);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = _connectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouPersistence(config);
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

    [Fact]
    public async Task Migration0025_ConvertsLegacyBuiltinValidatorKeys_PreservesNewExplicitRows_AndIsIdempotent()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        // Seed a legacy row (no validatorKey property) and a new-format row (explicit validatorKey: null).
        const string legacyFieldsJson = """
            [
              {"name":"d","dataType":"Date","required":true,"validationRegex":"date","isPersonalData":false},
              {"name":"custom_rx","dataType":"String","required":false,"validationRegex":"^[A-Z]+$","isPersonalData":false}
            ]
            """;

        const string newFieldsJson = """
            [
              {"name":"literal_none","dataType":"String","required":false,"validationRegex":"none","isPersonalData":false,"normalizerKey":null,"validatorKey":null}
            ]
            """;

        await conn.ExecuteAsync(
            """
            INSERT INTO hemou_meta.admin_document_types (name, description, classifier_rules, fields)
            VALUES
                ('LegacyType', 'Legacy override', '[]'::jsonb, CAST(@LegacyFields AS jsonb)),
                ('NewType', 'New override', '[]'::jsonb, CAST(@NewFields AS jsonb));
            """,
            new { LegacyFields = legacyFieldsJson, NewFields = newFieldsJson });

        // Run DbMigrationRunner to apply 0025_admin_document_types_legacy_validator_key.sql.
        var runner = _provider.GetRequiredService<DbMigrationRunner>();
        runner.RunMigrations();

        var legacyAfterFirst = await conn.ExecuteScalarAsync<string>(
            "SELECT fields::text FROM hemou_meta.admin_document_types WHERE name = 'LegacyType';");
        var newAfterFirst = await conn.ExecuteScalarAsync<string>(
            "SELECT fields::text FROM hemou_meta.admin_document_types WHERE name = 'NewType';");

        AssertMigratedState(legacyAfterFirst!, newAfterFirst!);

        // Re-execute the raw 0025 SQL directly to confirm strict idempotency.
        var assembly = typeof(DbMigrationRunner).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith("0025_admin_document_types_legacy_validator_key.sql", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        var migrationSql = await reader.ReadToEndAsync();

        await conn.ExecuteAsync(migrationSql);

        var legacyAfterSecond = await conn.ExecuteScalarAsync<string>(
            "SELECT fields::text FROM hemou_meta.admin_document_types WHERE name = 'LegacyType';");
        var newAfterSecond = await conn.ExecuteScalarAsync<string>(
            "SELECT fields::text FROM hemou_meta.admin_document_types WHERE name = 'NewType';");

        AssertMigratedState(legacyAfterSecond!, newAfterSecond!);
    }

    private static void AssertMigratedState(string legacyJson, string newJson)
    {
        using var legacyDoc = JsonDocument.Parse(legacyJson);
        var legacyItems = legacyDoc.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, legacyItems.Length);

        // Legacy built-in key "date" moved to validatorKey and removed from validationRegex.
        Assert.Equal("d", legacyItems[0].GetProperty("name").GetString());
        Assert.Equal("date", legacyItems[0].GetProperty("validatorKey").GetString());
        Assert.False(legacyItems[0].TryGetProperty("validationRegex", out _));

        // Legacy custom regex left untouched.
        Assert.Equal("custom_rx", legacyItems[1].GetProperty("name").GetString());
        Assert.Equal("^[A-Z]+$", legacyItems[1].GetProperty("validationRegex").GetString());
        Assert.False(legacyItems[1].TryGetProperty("validatorKey", out _));

        using var newDoc = JsonDocument.Parse(newJson);
        var newItem = Assert.Single(newDoc.RootElement.EnumerateArray());
        Assert.Equal("literal_none", newItem.GetProperty("name").GetString());
        Assert.Equal("none", newItem.GetProperty("validationRegex").GetString());
        Assert.True(newItem.TryGetProperty("validatorKey", out var vkProp));
        Assert.Equal(JsonValueKind.Null, vkProp.ValueKind);
    }

    private static bool IsPre0025TransactionalMigration(string resourceName)
    {
        const string marker = ".Persistence.Migrations.";
        var markerIndex = resourceName.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0 || resourceName.EndsWith(".nontransactional.sql", StringComparison.OrdinalIgnoreCase))
            return false;

        var scriptName = resourceName[(markerIndex + marker.Length)..];
        return scriptName.Length >= 5 && string.CompareOrdinal(scriptName[..5], "0025_") < 0;
    }
}
