using DbUp;
using DbUp.Engine.Output;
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

    private sealed class ScriptNameUpgradeLog(ILogger logger) : IUpgradeLog
    {
        public void LogTrace(string format, params object[] args) { }
        public void LogDebug(string format, params object[] args) { }
        public void LogInformation(string format, params object[] args) =>
            logger.LogInformation("DbUp: {Message}", string.Format(format, args));
        public void LogWarning(string format, params object[] args) =>
            logger.LogWarning("DbUp: {Message}", string.Format(format, args));
        public void LogError(string format, params object[] args) =>
            logger.LogError("DbUp: {Message}", string.Format(format, args));
        public void LogError(Exception ex, string format, params object[] args) =>
            logger.LogError(ex, "DbUp: {Message}", string.Format(format, args));
    }
}
