using DbUp;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Persistence;

public sealed class DbMigrationRunner(
    IOptions<DatabaseOptions> databaseOptions,
    ILogger<DbMigrationRunner> logger,
    DatabasePreflightChecker? preflightChecker = null,
    PreMigrationBackupGate? backupGate = null)
{
    public void RunMigrations()
    {
        var preflight = preflightChecker ?? new DatabasePreflightChecker(
            databaseOptions,
            Options.Create(new DatabaseSafetyOptions()),
            Options.Create(new DeploymentOptions()));
        preflight.EnsureValid();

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

        var gate = backupGate ?? new PreMigrationBackupGate(
            Options.Create(new DatabaseSafetyOptions()),
            TimeProvider.System);
        gate.Validate(scripts.Count > 0);

        foreach (var script in scripts)
            logger.LogInformation("Applying database migration script {ScriptName}", script.Name);

        var result = upgrader.PerformUpgrade();
        if (!result.Successful)
            throw new InvalidOperationException("Database migration failed.", result.Error);
    }
}
