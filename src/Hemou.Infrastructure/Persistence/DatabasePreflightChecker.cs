using System.Globalization;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Persistence;

public sealed class DatabasePreflightChecker(
    IOptions<DatabaseOptions> databaseOptions,
    IOptions<DatabaseSafetyOptions> safetyOptions,
    IOptions<DeploymentOptions> deploymentOptions)
{
    public DatabasePreflightResult Check()
    {
        var safety = safetyOptions.Value;
        var deployment = deploymentOptions.Value;

        using var conn = new NpgsqlConnection(databaseOptions.Value.Hemou);
        conn.Open();

        var versionNumText = ExecuteScalarString(conn, "SHOW server_version_num;");
        var pgMajorVersion = int.Parse(versionNumText, CultureInfo.InvariantCulture) / 10000;

        var pgVectorAvailable = ExecuteScalarBool(
            conn,
            "SELECT EXISTS(SELECT 1 FROM pg_available_extensions WHERE name = 'vector');");

        var sslInUse = ExecuteScalarBool(
            conn,
            "SELECT COALESCE((SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()), false);");

        var isSuperuser = ExecuteScalarBool(
            conn,
            "SELECT rolsuper FROM pg_roles WHERE rolname = current_user;");

        var violations = new List<string>();
        var isProduction = deployment.Mode == DeploymentMode.Production;

        if (pgMajorVersion != safety.ExpectedPgMajorVersion)
        {
            violations.Add(
                $"PostgreSQL major version {pgMajorVersion} does not match expected version {safety.ExpectedPgMajorVersion}.");
        }

        if (safety.RequirePgVector && !pgVectorAvailable)
        {
            violations.Add("PostgreSQL extension 'vector' (pgvector) is not available.");
        }

        if ((safety.RequireTls || isProduction) && !sslInUse)
        {
            violations.Add("Database connection is not using TLS/SSL.");
        }

        if (isProduction && isSuperuser)
        {
            violations.Add("Database role must not be a superuser in Production mode.");
        }

        return new DatabasePreflightResult(
            pgMajorVersion,
            pgVectorAvailable,
            sslInUse,
            isSuperuser,
            violations);
    }

    public void EnsureValid()
    {
        var result = Check();
        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                $"Database preflight check failed: {string.Join("; ", result.Violations)}");
        }
    }

    private static string ExecuteScalarString(NpgsqlConnection conn, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static bool ExecuteScalarBool(NpgsqlConnection conn, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToBoolean(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
