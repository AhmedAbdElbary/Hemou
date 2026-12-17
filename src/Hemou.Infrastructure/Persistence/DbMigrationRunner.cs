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

        while (true)
        {
            using var lockCmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@LockKey);", lockConn);
            lockCmd.Parameters.AddWithValue("LockKey", AdvisoryLockKeys.DbMigrations);
            if (lockCmd.ExecuteScalar() is true)
                break;

            Thread.Sleep(50);
        }

        try
        {
            using (var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS hemou_meta;", lockConn))
            {
                cmd.ExecuteNonQuery();
            }

            var transactionalConnectionManager = new ExistingPostgresConnectionManager(lockConn, connectionString);
            var transactionalUpgrader = DeployChanges.To
                .PostgresqlDatabase(transactionalConnectionManager)
                .WithScriptsEmbeddedInAssembly(
                    typeof(DbMigrationRunner).Assembly,
                    name => name.Contains(".Persistence.Migrations.", StringComparison.Ordinal) &&
                            !name.EndsWith(".nontransactional.sql", StringComparison.OrdinalIgnoreCase))
                .JournalToPostgresqlTable("hemou_meta", "schemaversions")
                .WithTransactionPerScript()
                .WithExecutionTimeout(TimeSpan.FromMinutes(30))
                .LogTo(new ScriptNameUpgradeLog(logger))
                .Build();

            var nonTransactionalConnectionManager = new ExistingPostgresConnectionManager(lockConn, connectionString);
            var nonTransactionalUpgrader = DeployChanges.To
                .PostgresqlDatabase(nonTransactionalConnectionManager)
                .WithScriptsEmbeddedInAssembly(
                    typeof(DbMigrationRunner).Assembly,
                    name => name.Contains(".Persistence.Migrations.", StringComparison.Ordinal) &&
                            name.EndsWith(".nontransactional.sql", StringComparison.OrdinalIgnoreCase))
                .JournalToPostgresqlTable("hemou_meta", "schemaversions")
                .WithoutTransaction()
                .WithExecutionTimeout(TimeSpan.FromMinutes(30))
                .LogTo(new ScriptNameUpgradeLog(logger))
                .Build();

            var transactionalScripts = transactionalUpgrader.GetScriptsToExecute();
            var nonTransactionalScripts = nonTransactionalUpgrader.GetScriptsToExecute();

            backupGate.Validate(transactionalScripts.Count > 0 || nonTransactionalScripts.Count > 0);

            foreach (var script in transactionalScripts)
                logger.LogInformation("Applying database migration script {ScriptName}", script.Name);

            var transactionalResult = transactionalUpgrader.PerformUpgrade();
            if (!transactionalResult.Successful)
                throw new InvalidOperationException("Database migration failed.", transactionalResult.Error);

            foreach (var script in nonTransactionalScripts)
                logger.LogInformation("Applying non-transactional database migration script {ScriptName}", script.Name);

            var nonTransactionalResult = nonTransactionalUpgrader.PerformUpgrade();
            if (!nonTransactionalResult.Successful)
                throw new InvalidOperationException("Non-transactional database migration failed.", nonTransactionalResult.Error);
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
