using DbUp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Persistence;

public sealed class DbMigrationRunner(
    IOptions<DatabaseOptions> databaseOptions,
    ILogger<DbMigrationRunner> logger)
{
    public void RunMigrations()
    {
        var connectionString = databaseOptions.Value.Hemou;

        using (var conn = new NpgsqlConnection(connectionString))
        {
            conn.Open();
            using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS hemou_meta;", conn);
            cmd.ExecuteNonQuery();
        }

        var upgrader = DeployChanges.To
            .PostgresqlDatabase(connectionString)
            .WithScriptsEmbeddedInAssembly(
                typeof(DbMigrationRunner).Assembly,
                name => name.Contains(".Persistence.Migrations.", StringComparison.Ordinal))
            .JournalToPostgresqlTable("hemou_meta", "schemaversions")
            .WithTransactionPerScript()
            .LogTo(new ScriptNameUpgradeLog(logger))
            .Build();

        var scripts = upgrader.GetScriptsToExecute();
        foreach (var script in scripts)
            logger.LogInformation("Applying database migration script {ScriptName}", script.Name);

        var result = upgrader.PerformUpgrade();
        if (!result.Successful)
            throw new InvalidOperationException("Database migration failed.", result.Error);
    }
}
