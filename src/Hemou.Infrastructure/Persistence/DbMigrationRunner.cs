using DbUp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Persistence;

public sealed class DbMigrationRunner(
    IOptions<DatabaseOptions> databaseOptions,
    ILogger<DbMigrationRunner> logger,
    DatabasePreflightChecker preflightChecker,
    PreMigrationBackupGate backupGate)
{
    public void RunMigrations()
    {
        preflightChecker.EnsureValid();

        var connectionString = databaseOptions.Value.Hemou;
        var lockConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false
        }.ConnectionString;

        using var lockConn = new NpgsqlConnection(lockConnectionString);
        lockConn.Open();

        using (var timeoutCmd = new NpgsqlCommand("SET idle_session_timeout = 0;", lockConn))
        {
            timeoutCmd.ExecuteNonQuery();
        }

        using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_lock(@LockKey);", lockConn))
        {
            lockCmd.CommandTimeout = 0;
            lockCmd.Parameters.AddWithValue("LockKey", AdvisoryLockKeys.DbMigrations);
            lockCmd.ExecuteNonQuery();
        }

        try
        {
            using (var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS hemou_meta;", lockConn))
            {
                cmd.ExecuteNonQuery();
            }

            var connectionManager = new ExistingPostgresConnectionManager(lockConn, connectionString);
            var upgrader = DeployChanges.To
                .PostgresqlDatabase(connectionManager)
                .WithScriptsEmbeddedInAssembly(
                    typeof(DbMigrationRunner).Assembly,
                    name => name.Contains(".Persistence.Migrations.", StringComparison.Ordinal))
                .JournalToPostgresqlTable("hemou_meta", "schemaversions")
                .WithTransactionPerScript()
                .LogTo(new ScriptNameUpgradeLog(logger))
                .Build();

            var scripts = upgrader.GetScriptsToExecute();

            backupGate.Validate(scripts.Count > 0);

            foreach (var script in scripts)
                logger.LogInformation("Applying database migration script {ScriptName}", script.Name);

            var result = upgrader.PerformUpgrade();
            if (!result.Successful)
                throw new InvalidOperationException("Database migration failed.", result.Error);
        }
        finally
        {
            try
            {
                if (lockConn.State == System.Data.ConnectionState.Open)
                {
                    using var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@LockKey);", lockConn);
                    unlockCmd.Parameters.AddWithValue("LockKey", AdvisoryLockKeys.DbMigrations);
                    unlockCmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to explicitly release migration advisory lock {LockKey}.", AdvisoryLockKeys.DbMigrations);
            }
        }
    }
}
